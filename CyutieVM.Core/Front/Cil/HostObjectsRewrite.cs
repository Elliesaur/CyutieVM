using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Arrays;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Generate.Forms;
using FieldAttributes = AsmResolver.PE.DotNet.Metadata.Tables.FieldAttributes;
using MethodAttributes = AsmResolver.PE.DotNet.Metadata.Tables.MethodAttributes;
using TypeAttributes = AsmResolver.PE.DotNet.Metadata.Tables.TypeAttributes;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Adds the members the host uses to find the class of an object and to make holders.</summary>
internal sealed class HostObjectsRewrite : IInputRewrite
{
    /// <summary>The type the boundary members are declared on.</summary>
    public const string OwnerName = " held";

    /// <summary>The entry the host calls to get the class of the object at an address.</summary>
    public const string FindClassName = "Kind";

    /// <summary>The member that makes a holder for one ordinal's class.</summary>
    public const string MakeName = "Make";

    private const string GetOrdinalName = "Tell";

    private const string BindsName = "Binds";

    private const string MakeFaultName = "MakeFault";

    private const string CallsName = "Calls";

    private const string BackName = "Back";

    /// <summary>The name of the entry that turns a delegate into a host delegate.</summary>
    public const string HostDelegateName = "Hand";

    private const string ThunkName = "Thunk";

    private const string HandleFieldName = "told";

    private static readonly ConditionalWeakTable<ModuleDefinition, HashSet<TypeDefinition>> HostTypes = new();

    private static readonly ConditionalWeakTable<ModuleDefinition, TypeDefinition> Owners = new();

    /// <summary>Finds the classes whose objects the host holds and adds the members the host calls for them.</summary>
    public void Apply(RewriteContext context)
    {
        var module = context.Module;
        var kept = new HashSet<MethodDefinition>(
            context.Unselected.Concat(context.Options.NativeMethods).Concat(context.Shims.Added.Keys),
            ReferenceEqualityComparer.Instance);
        context.HeldTypes = TargetEngine.HasObjectHolders(context.Options)
            ? Rewrite(module, HostObjectTypes.Of(module, kept), context.Unselected)
            : HostObjectTypes.None;
    }

    private static HostObjectTypes Rewrite(
        ModuleDefinition module, HostObjectTypes held, IReadOnlySet<MethodDefinition> kept)
    {
        RenameInnerOwners(module);
        if (held.IsEmpty) return held;

        // Once the host holds any of the program's objects a box of a program value may reach it too. The host holds
        // such a box as a stand-in.
        var owner = OwnerOf(module);
        held = held.WithStandIns(BoxStandIns.Declare(module, owner, BoxStandIns.BoxedValues(module, kept)));

        HostTypes.AddOrUpdate(module, new HashSet<TypeDefinition>(held.Types, ReferenceEqualityComparer.Instance));
        foreach (var type in held.Types.Concat(held.Faults)) Reachable(type);

        var corlib = module.CorLibTypeFactory;

        var kind = held.CalledBack ? CreateFindClass(module, owner, held) : null;

        var tell = new MethodDefinition(
            GetOrdinalName,
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(corlib.Int64, [corlib.Object]));
        tell.Parameters.PullUpdatesFromMethodSignature();
        var telling = new CilMethodBody();
        telling.Instructions.Add(CilOpCodes.Ldc_I8, 0L);
        telling.Instructions.Add(CilOpCodes.Ret);
        tell.CilMethodBody = telling;
        owner.Methods.Add(tell);

        // Fault properties and events are removed to keep their accessors from counting as members the host reaches.
        // Fault state belongs to the engine.
        foreach (var fault in held.Faults)
        {
            fault.Properties.Clear();
            fault.Events.Clear();
        }

        List<MethodDefinition> calling = [];
        for (var at = 0; at < held.Callbacks.Count; at++)
            calling.Add(Calling(module, owner, held.Callbacks[at], at));

        return held.Adding(
            kind,
            tell,
            held.Faults.Count > 0 ? Binding(module, owner) : null,
            calling,
            [.. owner.Methods.Where(HostDelegatesRewrite.IsHostDelegateEntry)]);
    }

    /// <summary>Adds the entry that turns a delegate of one type into a host delegate typed as an object.</summary>
    public static MethodDefinition AddHostDelegateEntry(ModuleDefinition module, TypeSignature passed, int at)
    {
        var corlib = module.CorLibTypeFactory;
        var hand = new MethodDefinition(
            $"{HostDelegateName}{at}",
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(corlib.Object, [module.DefaultImporter.ImportTypeSignature(passed)]));
        hand.Parameters.PullUpdatesFromMethodSignature();

        var body = new CilMethodBody();
        body.Instructions.Add(CilOpCodes.Ldarg_0);
        body.Instructions.Add(CilOpCodes.Ret);
        hand.CilMethodBody = body;
        OwnerOf(module).Methods.Add(hand);

        return hand;
    }

    private static TypeDefinition OwnerOf(ModuleDefinition module)
    {
        if (Owners.TryGetValue(module, out var existing) && ReferenceEquals(existing.DeclaringModule, module))
            return existing;

        RenameInnerOwners(module);
        var owner = new TypeDefinition(
            null,
            OwnerName,
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.Class,
            module.CorLibTypeFactory.Object.Type);
        module.TopLevelTypes.Add(owner);
        Owners.AddOrUpdate(module, owner);

        return owner;
    }

    private static void Reachable(TypeDefinition type)
    {
        for (var below = type; below is not null; below = below.BaseType as TypeDefinition)
        {
            for (var at = below; at is not null; at = at.DeclaringType)
            {
                if (at.DeclaringType is null || at.IsNestedPublic || at.IsNestedAssembly) continue;

                at.Attributes = (at.Attributes & ~TypeAttributes.VisibilityMask) | TypeAttributes.NestedAssembly;
            }
        }
    }

    private static void RenameInnerOwners(ModuleDefinition module)
    {
        Owners.TryGetValue(module, out var mine);
        var beneath = 0;
        foreach (var left in module.TopLevelTypes
                     .Where(type => type.Namespace is null && type.Name == OwnerName && !ReferenceEquals(type, mine))
                     .ToList())
            left.Name = $"{OwnerName} beneath {++beneath}";
    }

    // The entry takes an array as the host's list of its elements. It is copied in before the delegate runs and written
    // back after.
    private static MethodDefinition Calling(ModuleDefinition module, TypeDefinition owner, TypeSignature passed, int at)
    {
        var invoke = PassedDelegates.InvokeOf(passed)
                     ?? throw new InvalidOperationException($"'{passed.FullName}' declares no Invoke method.");
        var corlib = module.CorLibTypeFactory;
        var calls = new MethodDefinition(
            $"{CallsName}{at}",
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(
                IsCopied(invoke.ReturnType) ? corlib.Object : invoke.ReturnType,
                [corlib.Int64, .. invoke.ParameterTypes.Select(parameter => Crossed(module, parameter))]));
        calls.Parameters.PullUpdatesFromMethodSignature();

        var opened = PassedDelegates.OpenInvokeOf(passed)
                     ?? throw new InvalidOperationException($"'{passed.FullName}' declares no Invoke method.");
        var invoked = new MemberReference(
            module.DefaultImporter.ImportType(passed.ToTypeDefOrRef()),
            "Invoke",
            module.DefaultImporter.ImportMethodSignature(opened));

        var body = new CilMethodBody();
        var il = body.Instructions;
        var methods = module.GetAllTypes().SelectMany(type => type.Methods).ToList();
        List<(int Host, CilLocalVariable Copy, MethodDefinition ToHost)> copies = [];

        // Mark the value as a delegate the program made. The engine then invokes it even if the program also passes
        // delegates of this type as objects.
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Neg);
        il.Add(CilOpCodes.Call, HostObjectMark.OwnedBy(module));
        for (var parameter = 1; parameter < calls.Parameters.Count; parameter++)
        {
            il.Add(CilOpCodes.Ldarg, calls.Parameters[parameter]);
            var declared = invoke.ParameterTypes[parameter - 1];
            if (!IsCopied(declared)) continue;

            var (fromHost, toHost) = ArrayMarshalSynthesis.FindHostRunRoutines(methods)[ElementKey(declared)];
            var copy = new CilLocalVariable(declared);
            body.LocalVariables.Add(copy);
            copies.Add((parameter, copy, toHost));
            il.Add(CilOpCodes.Ldc_I4_1);
            il.Add(CilOpCodes.Call, fromHost);
            il.Add(CilOpCodes.Dup);
            il.Add(CilOpCodes.Stloc, copy);
        }

        il.Add(CilOpCodes.Callvirt, invoked);
        if (IsCopied(invoke.ReturnType))
        {
            var returned = invoke.ReturnType;
            il.Add(CilOpCodes.Ldc_I4_0);
            il.Add(CilOpCodes.Call, ArrayMarshalSynthesis.In(methods)[ElementKey(returned)].Outward);
        }

        foreach (var (host, copy, toHost) in copies)
        {
            il.Add(CilOpCodes.Ldloc, copy);
            il.Add(CilOpCodes.Ldarg, calls.Parameters[host]);
            il.Add(CilOpCodes.Ldc_I4_1);
            il.Add(CilOpCodes.Call, toHost);
        }

        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
        calls.CilMethodBody = body;
        owner.Methods.Add(calls);

        return calls;
    }

    private static TypeSignature Crossed(ModuleDefinition module, TypeSignature declared)
    {
        return IsCopied(declared) && declared is SzArrayTypeSignature { BaseType: var element }
            ? module.DefaultImporter.ImportType(typeof(IList<>)).MakeGenericInstanceType(false, [element])
            : declared;
    }

    // A callback passes an array as a copy. A host object array stays the host's.
    private static bool IsCopied(TypeSignature declared)
    {
        return declared is SzArrayTypeSignature && !MetadataFacts.IsHostObjectSlot(declared);
    }

    private static string ElementKey(TypeSignature array)
    {
        return ArrayMarshalSynthesis.ElementOf(array)
               ?? throw new InvalidOperationException($"No routine copies '{array.FullName}' across.");
    }

    private static MethodDefinition CreateFindClass(ModuleDefinition module, TypeDefinition owner, HostObjectTypes held)
    {
        var corlib = module.CorLibTypeFactory;
        var kind = new MethodDefinition(
            FindClassName,
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(corlib.Int64, [corlib.Int64]));
        kind.Parameters.PullUpdatesFromMethodSignature();

        var asking = new CilMethodBody();
        var il = asking.Instructions;
        foreach (var type in held.Types.Where(one => !one.IsAbstract && !held.StandIns.ContainsKey(one))
                     .OrderByDescending(Depth))
            AddClassTest(il, type, held.OrdinalOf(type));

        // The engine never creates a stand-in object. It keeps the box instead.
        foreach (var (standIn, boxed) in held.StandIns)
            AddClassTest(il, boxed, held.OrdinalOf(standIn));

        il.Add(CilOpCodes.Ldc_I8, 0L);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
        kind.CilMethodBody = asking;
        owner.Methods.Add(kind);

        return kind;
    }

    private static void AddClassTest(CilInstructionCollection il, ITypeDefOrRef tested, int ordinal)
    {
        var next = new CilInstructionLabel();
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Neg);
        il.Add(CilOpCodes.Isinst, tested);
        il.Add(CilOpCodes.Brfalse, next);
        il.Add(CilOpCodes.Ldc_I8, (long)ordinal);
        il.Add(CilOpCodes.Ret);
        next.Instruction = il.Add(CilOpCodes.Nop);
    }

    private static int Depth(TypeDefinition type)
    {
        var depth = 0;
        for (var above = type.BaseType as TypeDefinition; above is not null; above = above.BaseType as TypeDefinition)
            depth++;

        return depth;
    }

    private static MethodDefinition Binding(ModuleDefinition module, TypeDefinition owner)
    {
        var corlib = module.CorLibTypeFactory;
        var binds = new MethodDefinition(
            BindsName,
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(
                corlib.Void, [corlib.Int64, corlib.Int64, corlib.String, FaultSignature(module)]));
        binds.Parameters.PullUpdatesFromMethodSignature();

        var body = new CilMethodBody();
        body.Instructions.Add(CilOpCodes.Ret);
        binds.CilMethodBody = body;
        owner.Methods.Add(binds);

        return binds;
    }

    private static TypeSignature FaultSignature(ModuleDefinition module)
    {
        return module.CorLibTypeFactory.CorLibScope.CreateTypeReference("System", "Exception").ToTypeSignature(false);
    }

    /// <summary>Returns the members this rewrite wrote that ship as written. The eraser treats them as kept.</summary>
    public static IReadOnlyList<MethodDefinition> GetWrittenMembers(HostObjectTypes held)
    {
        if (held.GetOrdinal?.DeclaringType is not { } owner) return [];

        return
        [
            .. owner.Methods.Where(method => method.Name == MakeName || method.Name == MakeFaultName),
            .. held.Faults.SelectMany(fault => fault.Methods).Where(IsHolderConstructor),
            .. owner.NestedTypes.SelectMany(back => back.Methods)
        ];
    }

    /// <summary>Returns the member that makes the holder of one ordinal's fault after the compile.</summary>
    public static MethodDefinition? FindFaultMaker(HostObjectTypes held)
    {
        return held.GetOrdinal?.DeclaringType?.Methods.FirstOrDefault(method => method.Name == MakeFaultName);
    }

    public static IReadOnlyList<MethodDefinition> InnerMakers(ModuleDefinition module)
    {
        Owners.TryGetValue(module, out var mine);
        if (mine is not null && !ReferenceEquals(mine.DeclaringModule, module)) mine = null;

        List<MethodDefinition> makers = [];
        foreach (var owner in module.TopLevelTypes)
        {
            if (owner.Namespace is not null
                || ReferenceEquals(owner, mine)
                || owner.Name?.Value.StartsWith(OwnerName, StringComparison.Ordinal) != true)
                continue;

            makers.AddRange(owner.Methods.Where(method => method.Name == MakeName && method.CilMethodBody is not null));
        }

        return makers;
    }

    /// <summary>Returns the classes a level beneath this compile makes on the host.</summary>
    public static IReadOnlySet<TypeDefinition> InnerHostClasses(ModuleDefinition module)
    {
        HashSet<TypeDefinition> made = new(ReferenceEqualityComparer.Instance);
        foreach (var maker in InnerMakers(module))
        foreach (var instruction in maker.CilMethodBody!.Instructions)
            if (instruction is { OpCode.Code: CilCode.Ldtoken, Operand: TypeDefinition held })
                made.Add(held);

        return made;
    }

    /// <summary>Adds the members that make a holder of one class and of one fault.</summary>
    public static void Finish(ModuleDefinition module, HostObjectTypes held)
    {
        if (held.IsEmpty || held.GetOrdinal?.DeclaringType is not { } owner) return;

        owner.Methods.Add(Making(module, held));
        for (var at = 0; at < held.Callbacks.Count; at++)
            owner.NestedTypes.Add(Back(module, held.Callbacks[at], held.Calling[at], at));

        if (held.Faults.Count == 0) return;

        owner.Methods.Add(MakingFaults(module, owner, held));
    }

    public static bool HasHolder(TypeDefinition type)
    {
        return type.DeclaringModule is { } module
               && HostTypes.TryGetValue(module, out var held)
               && held.Contains(type);
    }

    /// <summary>
    ///     Returns the member that creates the host delegate for one number on the class bound to one delegate type.
    /// </summary>
    public static MethodDefinition? CallingBack(HostObjectTypes held, int at)
    {
        return held.GetOrdinal?.DeclaringType?.NestedTypes
            .FirstOrDefault(type => type.Name == $"{BackName}{at}")
            ?.Methods.FirstOrDefault(method => method.Name == ThunkName);
    }

    private static TypeDefinition Back(ModuleDefinition module, TypeSignature passed, MethodDefinition calls, int at)
    {
        var corlib = module.CorLibTypeFactory;
        var invoke = PassedDelegates.InvokeOf(passed)
                     ?? throw new InvalidOperationException($"'{passed.FullName}' declares no Invoke method.");

        var back = new TypeDefinition(
            null,
            $"{BackName}{at}",
            TypeAttributes.NestedAssembly | TypeAttributes.Sealed | TypeAttributes.Class,
            corlib.Object.Type);
        var told = new FieldDefinition(HandleFieldName, FieldAttributes.Private | FieldAttributes.InitOnly, corlib.Int64);
        back.Fields.Add(told);

        var made = new MethodDefinition(
            ".ctor",
            MethodAttributes.Assembly | MethodAttributes.HideBySig | MethodAttributes.SpecialName
            | MethodAttributes.RuntimeSpecialName,
            MethodSignature.CreateInstance(corlib.Void, [corlib.Int64]));
        made.Parameters.PullUpdatesFromMethodSignature();
        var making = new CilMethodBody();
        making.Instructions.Add(CilOpCodes.Ldarg_0);
        making.Instructions.Add(
            CilOpCodes.Call,
            new MemberReference(corlib.Object.Type, ".ctor", MethodSignature.CreateInstance(corlib.Void)));
        making.Instructions.Add(CilOpCodes.Ldarg_0);
        making.Instructions.Add(CilOpCodes.Ldarg_1);
        making.Instructions.Add(CilOpCodes.Stfld, told);
        making.Instructions.Add(CilOpCodes.Ret);
        made.CilMethodBody = making;
        back.Methods.Add(made);

        var calling = new MethodDefinition(
            "Invoke",
            MethodAttributes.Assembly | MethodAttributes.HideBySig,
            MethodSignature.CreateInstance(invoke.ReturnType, invoke.ParameterTypes));
        calling.Parameters.PullUpdatesFromMethodSignature();
        var body = new CilMethodBody();
        var il = body.Instructions;
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, told);
        foreach (var parameter in calling.Parameters) il.Add(CilOpCodes.Ldarg, parameter);
        il.Add(CilOpCodes.Call, calls);
        if (invoke.ReturnType is SzArrayTypeSignature) il.Add(CilOpCodes.Castclass, invoke.ReturnType.ToTypeDefOrRef());
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
        calling.CilMethodBody = body;
        back.Methods.Add(calling);

        var thunks = new FieldDefinition(
            "Thunks",
            FieldAttributes.Private | FieldAttributes.Static | FieldAttributes.InitOnly,
            module.DefaultImporter.ImportTypeSignature(typeof(ConcurrentDictionary<long, object>)));
        back.Fields.Add(thunks);
        back.Methods.Add(CreateTable(module, thunks));
        back.Methods.Add(Thunk(module, passed, thunks, made, calling));

        return back;
    }

    private static MethodDefinition CreateTable(ModuleDefinition module, FieldDefinition thunks)
    {
        var body = new CilMethodBody();
        body.Instructions.Add(
            CilOpCodes.Newobj,
            module.DefaultImporter.ImportMethod(
                typeof(ConcurrentDictionary<long, object>).GetConstructor(Type.EmptyTypes)
                ?? throw new InvalidOperationException("The host's table has no parameterless constructor.")));
        body.Instructions.Add(CilOpCodes.Stsfld, thunks);
        body.Instructions.Add(CilOpCodes.Ret);

        return new MethodDefinition(
            ".cctor",
            MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig
            | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName,
            MethodSignature.CreateStatic(module.CorLibTypeFactory.Void))
        {
            CilMethodBody = body
        };
    }

    private static IMethodDescriptor TableMember(ModuleDefinition module, string name, params Type[] parameters)
    {
        return module.DefaultImporter.ImportMethod(
            typeof(ConcurrentDictionary<long, object>).GetMethod(name, parameters)
            ?? throw new InvalidOperationException($"The host's table has no '{name}'."));
    }

    private static MethodDefinition Thunk(
        ModuleDefinition module,
        TypeSignature passed,
        FieldDefinition thunks,
        MethodDefinition made,
        MethodDefinition invoke)
    {
        var corlib = module.CorLibTypeFactory;
        var importer = module.DefaultImporter;
        var delegateType = importer.ImportTypeSignature(passed);
        var delegateRef = importer.ImportType(passed.ToTypeDefOrRef());
        var making = new MemberReference(
            delegateRef, ".ctor", MethodSignature.CreateInstance(corlib.Void, [corlib.Object, corlib.IntPtr]));
        var contains = TableMember(module, nameof(ConcurrentDictionary<long, object>.ContainsKey), typeof(long));
        var read = TableMember(module, "get_Item", typeof(long));
        var add = TableMember(
            module, nameof(ConcurrentDictionary<long, object>.GetOrAdd), typeof(long), typeof(object));

        var thunk = new MethodDefinition(
            ThunkName,
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(delegateType, [corlib.Int64]));
        thunk.Parameters.PullUpdatesFromMethodSignature();

        // Two threads may both make the delegate of one number. Both return the one the table keeps first.
        var body = new CilMethodBody();
        var il = body.Instructions;
        var make = new CilInstructionLabel();
        il.Add(CilOpCodes.Ldsfld, thunks);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Callvirt, contains);
        il.Add(CilOpCodes.Brfalse, make);
        il.Add(CilOpCodes.Ldsfld, thunks);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Callvirt, read);
        il.Add(CilOpCodes.Castclass, delegateRef);
        il.Add(CilOpCodes.Ret);
        make.Instruction = il.Add(CilOpCodes.Ldsfld, thunks);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Newobj, made);
        il.Add(CilOpCodes.Ldftn, invoke);
        il.Add(CilOpCodes.Newobj, making);
        il.Add(CilOpCodes.Callvirt, add);
        il.Add(CilOpCodes.Castclass, delegateRef);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
        thunk.CilMethodBody = body;

        return thunk;
    }

    private static MethodDefinition MakingFaults(ModuleDefinition module, TypeDefinition owner, HostObjectTypes held)
    {
        var corlib = module.CorLibTypeFactory;
        var fault = FaultSignature(module);
        Dictionary<TypeDefinition, MethodDefinition> made = new(ReferenceEqualityComparer.Instance);
        foreach (var type in held.Faults) MakeHolder(module, owner, type, made);

        var make = new MethodDefinition(
            MakeFaultName,
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(corlib.Object, [corlib.Int64, corlib.String, fault]));
        make.Parameters.PullUpdatesFromMethodSignature();

        var body = new CilMethodBody();
        var il = body.Instructions;
        foreach (var type in held.Faults)
        {
            if (type.IsAbstract) continue;

            var next = new CilInstructionLabel();
            il.Add(CilOpCodes.Ldarg_0);
            il.Add(CilOpCodes.Ldc_I8, (long)held.OrdinalOf(type));
            il.Add(CilOpCodes.Bne_Un, next);
            il.Add(CilOpCodes.Ldarg_1);
            il.Add(CilOpCodes.Ldarg_2);
            il.Add(CilOpCodes.Ldnull);
            il.Add(CilOpCodes.Newobj, made[type]);
            il.Add(CilOpCodes.Ret);
            next.Instruction = il.Add(CilOpCodes.Nop);
        }

        il.Add(CilOpCodes.Ldnull);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
        make.CilMethodBody = body;

        return make;
    }

    private static MethodDefinition MakeHolder(
        ModuleDefinition module,
        TypeDefinition owner,
        TypeDefinition type,
        Dictionary<TypeDefinition, MethodDefinition> made)
    {
        if (made.TryGetValue(type, out var existing)) return existing;

        var corlib = module.CorLibTypeFactory;
        var fault = FaultSignature(module);
        // The framework base that ends a fault chain takes a message and an inner exception like every holder in the
        // chain.
        IMethodDescriptor chained = type.BaseType is TypeDefinition declaredBase
            ? MakeHolder(module, owner, declaredBase, made)
            : new MemberReference(module.DefaultImporter.ImportType(type.BaseType!), ".ctor",
                MethodSignature.CreateInstance(corlib.Void, [corlib.String, fault]));

        var constructor = new MethodDefinition(
            ".ctor",
            MethodAttributes.Assembly | MethodAttributes.HideBySig | MethodAttributes.SpecialName
            | MethodAttributes.RuntimeSpecialName,
            MethodSignature.CreateInstance(corlib.Void, [corlib.String, fault, owner.ToTypeSignature()]));
        constructor.Parameters.PullUpdatesFromMethodSignature();

        var body = new CilMethodBody();
        var il = body.Instructions;
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Ldarg_2);
        if (type.BaseType is TypeDefinition) il.Add(CilOpCodes.Ldnull);
        il.Add(CilOpCodes.Call, chained);
        il.Add(CilOpCodes.Ret);
        constructor.CilMethodBody = body;
        type.Methods.Add(constructor);
        made[type] = constructor;

        return constructor;
    }

    private static bool IsHolderConstructor(MethodDefinition method)
    {
        return method is { IsConstructor: true, IsStatic: false }
               && method.Signature?.ParameterTypes is [_, _, TypeDefOrRefSignature { Type: TypeDefinition marker }]
               && marker.Name == OwnerName;
    }

    private static MethodDefinition Making(ModuleDefinition module, HostObjectTypes held)
    {
        var corlib = module.CorLibTypeFactory;
        var importer = module.DefaultImporter;
        var named = importer.ImportMethod(
            typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle), [typeof(RuntimeTypeHandle)])
            ?? throw new InvalidOperationException("Type.GetTypeFromHandle was not found."));
        var made = importer.ImportMethod(
            typeof(System.Runtime.CompilerServices.RuntimeHelpers).GetMethod(
                nameof(System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject), [typeof(Type)])
            ?? throw new InvalidOperationException("RuntimeHelpers.GetUninitializedObject was not found."));

        var make = new MethodDefinition(
            MakeName,
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(corlib.Object, [corlib.Int64]));
        make.Parameters.PullUpdatesFromMethodSignature();

        var body = new CilMethodBody();
        var il = body.Instructions;
        foreach (var type in held.Types)
        {
            if (type.IsAbstract) continue;

            var next = new CilInstructionLabel();
            il.Add(CilOpCodes.Ldarg_0);
            il.Add(CilOpCodes.Ldc_I8, (long)held.OrdinalOf(type));
            il.Add(CilOpCodes.Bne_Un, next);
            il.Add(CilOpCodes.Ldtoken, type);
            il.Add(CilOpCodes.Call, named);
            il.Add(CilOpCodes.Call, made);
            il.Add(CilOpCodes.Ret);
            next.Instruction = il.Add(CilOpCodes.Nop);
        }

        il.Add(CilOpCodes.Ldnull);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
        make.CilMethodBody = body;

        return make;
    }
}
