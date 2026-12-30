using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Generate.Emit.Memory;

namespace CyutieVM.Core.Generate.Emit.Host;

/// <summary>Contains the host objects a callee interns and returns each as the number that refers to it.</summary>
internal sealed class HostHandles
{
    private const int Opening = 16;

    private static readonly ConditionalWeakTable<MethodDefinition, HostHandles> Declared = new();

    private readonly Dictionary<TypeSignature, MethodDefinition> _boxes = new(SignatureComparer.Default);
    private readonly IlTarget _target;

    private HostHandles(
        IlTarget target,
        MethodDefinition interns,
        MethodDefinition resolves,
        MethodDefinition? binds,
        UnusedHandles? forgetting,
        MethodDefinition? keeps)
    {
        _target = target;
        Interns = interns;
        Resolves = resolves;
        Binds = binds;
        Forgetting = forgetting;
        Retains = keeps;
    }

    public MethodDefinition Interns { get; }

    public MethodDefinition Resolves { get; }

    /// <summary>Gets the member that binds a holder made elsewhere to the address it represents.</summary>
    public MethodDefinition? Binds { get; }

    /// <summary>
    /// Gets the object that gives back the ordinals no location refers to. <c>null</c> means the heap is static.
    /// </summary>
    public UnusedHandles? Forgetting { get; }

    /// <summary>Gets the member that keeps an engine object reachable for as long as the host may hold it.</summary>
    public MethodDefinition? Retains { get; }

    /// <summary>Returns the table behind the member that gives an object its number.</summary>
    public static HostHandles? Behind(MethodDefinition? interns)
    {
        return interns is not null && Declared.TryGetValue(interns, out var handles) ? handles : null;
    }

    public static HostHandles DeclaredIn(IlTarget target)
    {
        var module = target.Holder.DeclaringModule
            ?? throw new EmissionException("This target's holder belongs to no module.");

        var corlib = module.CorLibTypeFactory;
        var objects = corlib.Object.MakeSzArrayType();
        var held = new FieldDefinition(target.NextName(), EngineAccess.Field, objects);

        var counted = new FieldDefinition(target.NextName(), EngineAccess.Field, corlib.Int32);

        // One object is passed as the same number while the table holds it. The program then sees two passes of it as
        // one reference.
        var ordinals = target.RunByClr
            ? new FieldDefinition(target.NextName(), EngineAccess.Field,
                module.DefaultImporter.ImportTypeSignature(typeof(Dictionary<object, long>)))
            : null;

        target.Holder.Fields.Add(held);
        target.Holder.Fields.Add(counted);
        if (ordinals is not null) target.Holder.Fields.Add(ordinals);

        var interns = new MethodDefinition(
            target.NextName(),
            EngineAccess.Member,
            MethodSignature.CreateStatic(corlib.Int64, [corlib.Object]));

        var resolves = new MethodDefinition(
            target.NextName(),
            EngineAccess.Member,
            MethodSignature.CreateStatic(corlib.Object, [corlib.Int64]));

        target.Holder.Methods.Add(interns);
        target.Holder.Methods.Add(resolves);

        // Where the table forgets, each call a callee makes requests a collection and then numbers the object through a
        // separate member. The monitor is held across that member to keep a thread holding the table from waiting for
        // the heap.
        var heap = target.Collected;
        var forgetting = target.Forgets ? UnusedHandles.DeclaredIn(target, held, counted, ordinals) : null;
        var minting = interns;
        if (forgetting is not null)
        {
            minting = new MethodDefinition(target.NextName(), EngineAccess.Member, interns.Signature);
            target.Holder.Methods.Add(minting);
            WritePressing(interns, minting, forgetting, target.Defers ? null : forgetting.Collects);
        }

        var gate = target.Isolates ? EngineSpinLock.Declare(target) : null;
        var readsTable = resolves;
        MethodDefinition? binds = null;
        if (Holding(module) is { } boundary)
        {
            // Where the host receives holders for this module's objects, a holder interns as its negated address and a
            // negative number resolves to that holder. Other objects use table numbers and both members reach the table
            // through their own members.
            var internsInTable = new MethodDefinition(target.NextName(), EngineAccess.Member, interns.Signature);
            var resolvesInTable = new MethodDefinition(target.NextName(), EngineAccess.Member, resolves.Signature);
            target.Holder.Methods.Add(internsInTable);
            target.Holder.Methods.Add(resolvesInTable);
            WriteInterning(module, internsInTable, held, counted, ordinals, objects, forgetting);
            WriteResolving(resolvesInTable, held, counted);

            var byAddress = new FieldDefinition(
                target.NextName(), EngineAccess.Field, module.DefaultImporter.ImportTypeSignature(typeof(Dictionary<long, object>)));
            var byObject = new FieldDefinition(
                target.NextName(), EngineAccess.Field, module.DefaultImporter.ImportTypeSignature(typeof(Dictionary<object, long>)));
            target.Holder.Fields.Add(byAddress);
            target.Holder.Fields.Add(byObject);

            var holds = new MethodDefinition(
                target.NextName(),
                EngineAccess.Member,
                MethodSignature.CreateStatic(corlib.Object, [corlib.Int64]));
            target.Holder.Methods.Add(holds);

            binds = new MethodDefinition(
                target.NextName(),
                EngineAccess.Member,
                MethodSignature.CreateStatic(corlib.Void, [corlib.Int64, corlib.Object]));
            target.Holder.Methods.Add(binds);

            WriteStore(target, holds, binds, byAddress, boundary, gate);
            WriteBinding(module, binds, byAddress, byObject, target.Collected);
            WriteDistinguish(module, minting, internsInTable, byObject);
            WriteReading(resolves, resolvesInTable, holds);
            readsTable = resolvesInTable;
        }
        else
        {
            WriteInterning(module, minting, held, counted, ordinals, objects, forgetting);
            WriteResolving(resolves, held, counted);
        }

        var keeps = heap is not null ? WriteRetain(target, heap) : null;
        if (gate is not null)
        {
            Guarded(gate, minting);

            // Only the table's own number members are guarded whole here. A holder's store takes the gate around each
            // access to the table itself and never while the engine works out which class an address is.
            Guarded(gate, readsTable);
            if (binds is not null) Guarded(gate, binds);
            if (forgetting is not null) Guarded(gate, forgetting.Sweeps);
        }

        var handles = new HostHandles(target, interns, resolves, binds, forgetting, keeps);
        Declared.AddOrUpdate(interns, handles);

        return handles;
    }

    /// <summary>
    ///     Returns the member that gives back the box a value of one type lives in or a box of the type's default.
    /// </summary>
    public MethodDefinition BoxOf(TypeSignature value)
    {
        if (_boxes.TryGetValue(value, out var existing)) return existing;

        var module = _target.Holder.DeclaringModule!;
        var corlib = module.CorLibTypeFactory;
        var boxes = new MethodDefinition(
            _target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(corlib.Object, [corlib.Object]));
        _target.Holder.Methods.Add(boxes);
        _boxes[value] = boxes;

        // A callee reads a held value through this member to keep its own code straight with nothing on the stack
        // across a branch. A level that compiles the callee again can lower such code.
        var imported = module.DefaultImporter.ImportTypeSignature(value);

        var body = new CilMethodBody();
        boxes.CilMethodBody = body;
        var il = body.Instructions;
        var held = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Brtrue, held);
        var creates = module.DefaultImporter.ImportMethod(
            typeof(Activator).GetMethod(nameof(Activator.CreateInstance), Type.EmptyTypes)!);
        il.Add(CilOpCodes.Call, ((IMethodDefOrRef)creates).MakeGenericInstanceMethod([imported]));
        il.Add(CilOpCodes.Box, imported.ToTypeDefOrRef());
        il.Add(CilOpCodes.Ret);
        held.Instruction = il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ret);

        return boxes;
    }

    private static void WritePressing(
        MethodDefinition interns, MethodDefinition minting, UnusedHandles forgetting, IMethodDescriptor? collects)
    {
        var body = new CilMethodBody();
        interns.CilMethodBody = body;
        var il = body.Instructions;
        var nothing = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Brfalse, nothing);
        if (collects is not null) forgetting.WritePressing(il, collects);
        nothing.Instruction = il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Call, minting);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
    }

    private static MethodDefinition WriteRetain(IlTarget target, ManagedHeap heap)
    {
        var corlib = target.Holder.DeclaringModule!.CorLibTypeFactory;
        var keeps = new MethodDefinition(
            target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(corlib.Void, [corlib.Int64]));
        keeps.Parameters.PullUpdatesFromMethodSignature();
        target.Holder.Methods.Add(keeps);

        var body = new CilMethodBody();
        keeps.CilMethodBody = body;
        body.Instructions.Add(CilOpCodes.Ldsfld, heap.Holder);
        body.Instructions.Add(CilOpCodes.Ldarg_0);
        body.Instructions.Add(CilOpCodes.Callvirt, heap.Cloned.Retain);
        body.Instructions.Add(CilOpCodes.Ret);

        return keeps;
    }

    private static (MethodDefinition? Kind, MethodDefinition? Make)? Holding(ModuleDefinition module)
    {
        var owner = module.TopLevelTypes.FirstOrDefault(
            type => type.Namespace is null && type.Name == HostObjectsRewrite.OwnerName);
        if (owner is null) return null;

        var kind = owner.Methods.FirstOrDefault(method => method.Name == HostObjectsRewrite.FindClassName);
        var make = owner.Methods.FirstOrDefault(method => method.Name == HostObjectsRewrite.MakeName);

        return (kind, make);
    }

    // Returns the holder the table has for the address or a new one for the class the engine returns. The gate is
    // released while the engine runs because an entry may wait for a collection that takes the gate.
    private static void WriteStore(
        IlTarget target,
        MethodDefinition holds,
        MethodDefinition binds,
        FieldDefinition byAddress,
        (MethodDefinition? Kind, MethodDefinition? Make) boundary,
        EngineSpinLock? gate)
    {
        var module = target.Holder.DeclaringModule
                     ?? throw new EmissionException("This target's holder belongs to no module.");
        var corlib = module.CorLibTypeFactory;
        var known = new MethodDefinition(
            target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(corlib.Object, [corlib.Int64]));
        target.Holder.Methods.Add(known);
        WriteKnown(module, known, byAddress);

        var body = new CilMethodBody();
        holds.CilMethodBody = body;
        var made = new CilLocalVariable(corlib.Object);
        body.LocalVariables.Add(made);

        var il = body.Instructions;
        var asking = new CilInstructionLabel();
        var nothing = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Call, known);
        il.Add(CilOpCodes.Dup);
        il.Add(CilOpCodes.Brfalse, asking);
        il.Add(CilOpCodes.Ret);
        asking.Instruction = il.Add(CilOpCodes.Pop);

        if (boundary is { Kind: { } kind, Make: { } make })
        {
            var bound = new MethodDefinition(
                target.NextName(),
                EngineAccess.Member,
                MethodSignature.CreateStatic(corlib.Object, [corlib.Int64, corlib.Object]));
            target.Holder.Methods.Add(bound);
            WriteBound(bound, known, binds);
            if (gate is not null) Guarded(gate, bound);

            il.Add(CilOpCodes.Ldarg_0);
            il.Add(CilOpCodes.Neg);
            il.Add(CilOpCodes.Call, kind);
            il.Add(CilOpCodes.Call, make);
            il.Add(CilOpCodes.Stloc, made);
            il.Add(CilOpCodes.Ldloc, made);
            il.Add(CilOpCodes.Brfalse, nothing);
            il.Add(CilOpCodes.Ldarg_0);
            il.Add(CilOpCodes.Ldloc, made);
            il.Add(CilOpCodes.Call, bound);
            il.Add(CilOpCodes.Ret);
        }

        nothing.Instruction = il.Add(CilOpCodes.Nop);
        WriteRelease(module.DefaultImporter, il);
        il.OptimizeMacros();

        if (gate is not null) Guarded(gate, known);
    }

    private static void WriteKnown(ModuleDefinition module, MethodDefinition known, FieldDefinition byAddress)
    {
        var importer = module.DefaultImporter;
        var body = new CilMethodBody();
        known.CilMethodBody = body;

        var il = body.Instructions;
        var none = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldsfld, byAddress);
        il.Add(CilOpCodes.Brfalse, none);
        il.Add(CilOpCodes.Ldsfld, byAddress);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Callvirt, Member(importer, typeof(Dictionary<long, object>), "ContainsKey"));
        il.Add(CilOpCodes.Brfalse, none);
        il.Add(CilOpCodes.Ldsfld, byAddress);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Callvirt, Member(importer, typeof(Dictionary<long, object>), "get_Item"));
        il.Add(CilOpCodes.Ret);
        none.Instruction = il.Add(CilOpCodes.Ldnull);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
    }

    // Returns the holder bound to the address and binds the given one if there is none. Two threads that each make a
    // holder both get the first one bound.
    private static void WriteBound(MethodDefinition bound, MethodDefinition known, MethodDefinition binds)
    {
        var body = new CilMethodBody();
        bound.CilMethodBody = body;

        var il = body.Instructions;
        var binding = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Call, known);
        il.Add(CilOpCodes.Dup);
        il.Add(CilOpCodes.Brfalse, binding);
        il.Add(CilOpCodes.Ret);
        binding.Instruction = il.Add(CilOpCodes.Pop);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Call, binds);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
    }

    private static void WriteRelease(ReferenceImporter importer, CilInstructionCollection il)
    {
        il.Add(CilOpCodes.Newobj, importer.ImportMethod(
            typeof(InvalidOperationException).GetConstructor(Type.EmptyTypes)
            ?? throw new EmissionException("The host has no fault made without a message.")));
        il.Add(CilOpCodes.Throw);
    }

    private static void WriteBinding(
        ModuleDefinition module,
        MethodDefinition binds,
        FieldDefinition byAddress,
        FieldDefinition byObject,
        ManagedHeap? heap)
    {
        var importer = module.DefaultImporter;
        var body = new CilMethodBody();
        binds.CilMethodBody = body;

        var il = body.Instructions;
        var opened = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldsfld, byAddress);
        il.Add(CilOpCodes.Brtrue, opened);
        il.Add(CilOpCodes.Newobj, Constructor(importer, typeof(Dictionary<long, object>)));
        il.Add(CilOpCodes.Stsfld, byAddress);
        WriteIdentityTable(importer, il);
        il.Add(CilOpCodes.Stsfld, byObject);

        opened.Instruction = il.Add(CilOpCodes.Ldsfld, byAddress);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Callvirt, Member(importer, typeof(Dictionary<long, object>), "set_Item"));
        il.Add(CilOpCodes.Ldsfld, byObject);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Callvirt, Member(importer, typeof(Dictionary<object, long>), "set_Item"));
        if (heap is not null)
        {
            il.Add(CilOpCodes.Ldsfld, heap.Holder);
            il.Add(CilOpCodes.Ldarg_0);
            il.Add(CilOpCodes.Callvirt, heap.Cloned.Retain);
        }

        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
    }

    private static void WriteDistinguish(
        ModuleDefinition module, MethodDefinition interns, MethodDefinition inTable, FieldDefinition byObject)
    {
        var importer = module.DefaultImporter;
        var body = new CilMethodBody();
        interns.CilMethodBody = body;

        var il = body.Instructions;
        var table = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Brfalse, table);
        il.Add(CilOpCodes.Ldsfld, byObject);
        il.Add(CilOpCodes.Brfalse, table);
        il.Add(CilOpCodes.Ldsfld, byObject);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Callvirt, Member(importer, typeof(Dictionary<object, long>), "ContainsKey"));
        il.Add(CilOpCodes.Brfalse, table);
        il.Add(CilOpCodes.Ldsfld, byObject);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Callvirt, Member(importer, typeof(Dictionary<object, long>), "get_Item"));
        il.Add(CilOpCodes.Neg);
        il.Add(CilOpCodes.Ret);

        table.Instruction = il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Call, inTable);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
    }

    private static void WriteReading(MethodDefinition resolves, MethodDefinition inTable, MethodDefinition holds)
    {
        var body = new CilMethodBody();
        resolves.CilMethodBody = body;
        var il = body.Instructions;
        var table = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Bge, table);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Neg);
        il.Add(CilOpCodes.Call, holds);
        il.Add(CilOpCodes.Ret);

        table.Instruction = il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Call, inTable);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
    }

    private static void WriteIdentityTable(ReferenceImporter importer, CilInstructionCollection il)
    {
        il.Add(CilOpCodes.Call, importer.ImportMethod(
            typeof(ReferenceEqualityComparer).GetProperty(nameof(ReferenceEqualityComparer.Instance))!.GetMethod!));
        il.Add(CilOpCodes.Newobj, importer.ImportMethod(
            typeof(Dictionary<object, long>).GetConstructor([typeof(IEqualityComparer<object>)])
            ?? throw new EmissionException("The host has no table keyed by a thing's own identity.")));
    }

    private static IMethodDescriptor Member(ReferenceImporter importer, Type declaring, string name)
    {
        return importer.ImportMethod(
            declaring.GetMethod(name)
            ?? throw new EmissionException($"The host has no '{name}' on {declaring.Name}."));
    }

    private static IMethodDescriptor Constructor(ReferenceImporter importer, Type declaring)
    {
        return importer.ImportMethod(
            declaring.GetConstructor(Type.EmptyTypes)
            ?? throw new EmissionException($"The host has no making of an empty {declaring.Name}."));
    }

    private static void Guarded(EngineSpinLock gate, MethodDefinition member)
    {
        EnclosedBody.Enclose(
            member,
            [new CilInstruction(CilOpCodes.Call, gate.Enters)],
            [new CilInstruction(CilOpCodes.Call, gate.Exits)]);
    }

    private static void WriteInterning(
        ModuleDefinition module,
        MethodDefinition interns,
        FieldDefinition held,
        FieldDefinition counted,
        FieldDefinition? ordinals,
        TypeSignature objects,
        UnusedHandles? forgetting)
    {
        var importer = module.DefaultImporter;
        var body = new CilMethodBody();
        interns.CilMethodBody = body;
        body.InitializeLocals = true;
        var widened = new CilLocalVariable(objects);
        body.LocalVariables.Add(widened);
        var known = new CilLocalVariable(module.CorLibTypeFactory.Int64);
        body.LocalVariables.Add(known);

        var il = body.Instructions;
        var nothing = new CilInstructionLabel();
        var fresh = new CilInstructionLabel();
        var room = new CilInstructionLabel();
        var appending = new CilInstructionLabel();
        var opened = new CilInstructionLabel();
        var unknown = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Brfalse, nothing);
        if (ordinals is not null)
        {
            il.Add(CilOpCodes.Ldsfld, ordinals);
            il.Add(CilOpCodes.Brtrue, opened);
            WriteIdentityTable(importer, il);
            il.Add(CilOpCodes.Stsfld, ordinals);
            opened.Instruction = il.Add(CilOpCodes.Ldsfld, ordinals);
            il.Add(CilOpCodes.Ldarg_0);
            il.Add(CilOpCodes.Ldloca, known);
            il.Add(CilOpCodes.Callvirt, Member(importer, typeof(Dictionary<object, long>), "TryGetValue"));
            il.Add(CilOpCodes.Brfalse, unknown);
            forgetting?.WriteKept(body, known);
            il.Add(CilOpCodes.Ldloc, known);
            il.Add(CilOpCodes.Ret);
        }

        unknown.Instruction = il.Add(CilOpCodes.Nop);
        forgetting?.WriteReused(body, appending);
        appending.Instruction = il.Add(CilOpCodes.Ldsfld, held);
        il.Add(CilOpCodes.Brfalse, fresh);
        il.Add(CilOpCodes.Ldsfld, counted);
        il.Add(CilOpCodes.Ldsfld, held);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Blt, room);

        il.Add(CilOpCodes.Ldsfld, counted);
        il.Add(CilOpCodes.Ldsfld, counted);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Ldc_I4, Opening);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Newarr, module.CorLibTypeFactory.Object.Type);
        il.Add(CilOpCodes.Stloc, widened);
        il.Add(CilOpCodes.Ldsfld, held);
        il.Add(CilOpCodes.Ldloc, widened);
        il.Add(CilOpCodes.Ldsfld, counted);
        RunWriting.Copy(body, module, module.CorLibTypeFactory.Object);
        il.Add(CilOpCodes.Ldloc, widened);
        il.Add(CilOpCodes.Stsfld, held);
        il.Add(CilOpCodes.Br, room);

        fresh.Instruction = il.Add(CilOpCodes.Ldc_I4, Opening);
        il.Add(CilOpCodes.Newarr, module.CorLibTypeFactory.Object.Type);
        il.Add(CilOpCodes.Stsfld, held);

        room.Instruction = il.Add(CilOpCodes.Nop);
        forgetting?.WriteAppended(body);
        il.Add(CilOpCodes.Ldsfld, held);
        il.Add(CilOpCodes.Ldsfld, counted);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Stelem_Ref);
        il.Add(CilOpCodes.Ldsfld, counted);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stsfld, counted);
        if (ordinals is not null)
        {
            il.Add(CilOpCodes.Ldsfld, ordinals);
            il.Add(CilOpCodes.Ldarg_0);
            il.Add(CilOpCodes.Ldsfld, counted);
            il.Add(CilOpCodes.Conv_I8);
            il.Add(CilOpCodes.Callvirt, Member(importer, typeof(Dictionary<object, long>), "set_Item"));
        }

        il.Add(CilOpCodes.Ldsfld, counted);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Ret);

        nothing.Instruction = il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
    }

    private static void WriteResolving(
        MethodDefinition resolves, FieldDefinition held, FieldDefinition counted)
    {
        var body = new CilMethodBody();
        resolves.CilMethodBody = body;
        var il = body.Instructions;
        var nothing = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Blt, nothing);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldsfld, counted);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Bgt, nothing);
        il.Add(CilOpCodes.Ldsfld, held);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Ldelem_Ref);
        il.Add(CilOpCodes.Ret);

        nothing.Instruction = il.Add(CilOpCodes.Ldnull);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
    }
}
