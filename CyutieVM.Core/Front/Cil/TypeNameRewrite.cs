using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Produces the shipped names of program types inside the program because the host has no type to ask.
/// </summary>
internal sealed class TypeNameRewrite : IInputRewrite
{
    private const string HolderName = "OwnTypeNames";

    // Each of these members only writes an object's text and has a string overload.
    private static readonly (string Namespace, string Type, string Member)[] TextOnly =
    [
        ("System", "Console", "Write"), ("System", "Console", "WriteLine"),
        ("System.IO", "TextWriter", "Write"), ("System.IO", "TextWriter", "WriteLine"),
        ("System.Text", "StringBuilder", "Append")
    ];

    private readonly Dictionary<(TypeDefinition, bool), MethodDefinition> _routines = [];
    private readonly Dictionary<(string, bool), MethodDefinition> _choices = [];
    private OwnTypeSources? _sources;

    public void Apply(RewriteContext context)
    {
        _sources = new OwnTypeSources(context.Module);
        foreach (var method in context.Module.GetAllTypes().SelectMany(type => type.Methods).ToList())
        {
            if (method.CilMethodBody is not { } body
                || !body.Instructions.Any(instruction => IsTypeValue(instruction)
                                                         || _sources.TypesOf(instruction) is not null))
                continue;

            AskText(context, body);
            RewriteNames(context, body);
        }
    }

    // Inserts a ToString call before each member that only writes text. The next step replaces that call.
    private void AskText(RewriteContext context, CilMethodBody body)
    {
        var stack = LiftedBody.Of(body).Stack;
        List<(CilInstruction Sink, CilInstruction Value)> sinks = [];
        foreach (var sink in body.Instructions)
            if (sink is { OpCode.Code: CilCode.Call or CilCode.Callvirt, Operand: IMethodDescriptor callee }
                && IsTextOnly(callee)
                && callee.Signature?.ParameterTypes is [{ } taken] && taken.IsTypeOf("System", "Object")
                && stack.Find(sink, 0) is { } value
                && (OwnType(LiftedBody.Of(body), sink, 0, stack) is not null || _sources!.TypesOf(value) is not null))
                sinks.Add((sink, value));

        if (sinks.Count == 0) return;

        var module = context.Module;
        var text = module.CorLibTypeFactory.String;
        var toText = new MemberReference(module.CorLibTypeFactory.Object.Type, "ToString",
            MethodSignature.CreateInstance(text));
        foreach (var (sink, value) in sinks)
        {
            var callee = (IMethodDescriptor)sink.Operand!;
            body.Instructions.Insert(body.Instructions.IndexOf(value) + 1,
                new CilInstruction(CilOpCodes.Callvirt, toText));
            sink.Operand = new MemberReference(callee.DeclaringType as IMemberRefParent, callee.Name,
                new MethodSignature(callee.Signature!.Attributes, callee.Signature.ReturnType, [text]));
        }

        body.SizeBranches();
    }

    private void RewriteNames(RewriteContext context, CilMethodBody body)
    {
        var view = LiftedBody.Of(body);
        List<(CilInstruction Call, bool Full, (TypeDefinition Type, CilInstruction[] Making)? Known,
            CilInstruction? TypeCall, TypeDefinition? Declared)> sites = [];
        List<(CilInstruction Call, bool Full, CilInstruction Given, IReadOnlyList<TypeDefinition> Types)> kept = [];
        foreach (var call in body.Instructions)
        {
            if (ReadsFullName(call) is not { } full) continue;

            if (ReflectionSiteLowering.OwnTypeof(view, call, 0) is { } known)
                sites.Add((call, full, known, null, null));
            else if (view.Stack.Find(call, 0) is { } requested && DeclaredTypeOf(requested, view.Stack) is { } declared)
                sites.Add((call, full, null, requested, declared));
            else if (view.Stack.Find(call, 0) is { } given && _sources!.TypesOf(given) is { } types)
                kept.Add((call, full, given, types));
        }

        foreach (var (call, full, given, types) in kept)
        {
            if (types is [var only] && given.OpCode.Code == CilCode.Call)
            {
                call.Become(CilOpCodes.Pop, null);
                body.Instructions.Insert(body.Instructions.IndexOf(call) + 1,
                    new CilInstruction(CilOpCodes.Ldstr, NameOf(context.Names, only, full)));
                continue;
            }

            call.Become(CilOpCodes.Call, Choice(context, types, full));
        }

        foreach (var (call, full, known, wanted, declared) in sites)
        {
            if (known is var (type, making))
            {
                foreach (var made in making) made.Become(CilOpCodes.Nop, null);
                call.Become(CilOpCodes.Ldstr, NameOf(context.Names, type, full));
                continue;
            }

            if (Routine(context, declared!, full) is not { } routine) continue;

            wanted!.Become(CilOpCodes.Nop, null);
            call.Become(CilOpCodes.Call, routine);
        }

        if (sites.Count > 0 || kept.Count > 0) body.SizeBranches();
    }

    // Builds `static string Name(Type type)`. A null type faults as a call on it would.
    private MethodDefinition Choice(RewriteContext context, IReadOnlyList<TypeDefinition> types, bool full)
    {
        var key = (string.Join(",", types.Select(type => type.FullName)), full);
        if (_choices.TryGetValue(key, out var known)) return known;

        var module = context.Module;
        var importer = module.DefaultImporter;
        var typeOf = importer.ImportMethod(typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!);
        var same = importer.ImportMethod(typeof(Type).GetMethod("op_Equality")!);
        var fault = importer.ImportMethod(typeof(NullReferenceException).GetConstructor(Type.EmptyTypes)!);

        var choice = new MethodDefinition($"Choose{_choices.Count}",
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(module.CorLibTypeFactory.String,
                [importer.ImportTypeSignature(typeof(Type))]));
        var body = new CilMethodBody();
        choice.CilMethodBody = body;
        var il = body.Instructions;

        var next = new CilInstructionLabel();
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Brtrue, next);
        il.Add(CilOpCodes.Newobj, fault);
        il.Add(CilOpCodes.Throw);
        for (var at = 0; at < types.Count; at++)
        {
            next.Instruction = il.Add(CilOpCodes.Nop);
            if (at < types.Count - 1)
            {
                next = new CilInstructionLabel();
                il.Add(CilOpCodes.Ldarg_0);
                il.Add(CilOpCodes.Ldtoken, types[at]);
                il.Add(CilOpCodes.Call, typeOf);
                il.Add(CilOpCodes.Call, same);
                il.Add(CilOpCodes.Brfalse, next);
            }

            il.Add(CilOpCodes.Ldstr, NameOf(context.Names, types[at], full));
            il.Add(CilOpCodes.Ret);
        }

        Holder(module).Methods.Add(choice);
        choice.Parameters.PullUpdatesFromMethodSignature();
        _choices[key] = choice;

        return choice;
    }

    // Builds `static string Name(Declared value)`. A null value faults as GetType on it would.
    private MethodDefinition? Routine(RewriteContext context, TypeDefinition declared, bool full)
    {
        if (_routines.TryGetValue((declared, full), out var known)) return known;

        var module = context.Module;
        List<TypeDefinition> candidates =
        [
            .. module.GetAllTypes().Where(type => type is { IsInterface: false, IsAbstract: false, IsValueType: false }
                                                  && type.GenericParameters.Count == 0
                                                  && TypeHierarchy.Inherits(type, declared))
        ];
        if (candidates.Count == 0) return null;

        var corlib = module.CorLibTypeFactory;
        var importer = module.DefaultImporter;
        var getType = importer.ImportMethod(typeof(object).GetMethod(nameof(GetType))!);
        var typeOf = importer.ImportMethod(typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!);
        var same = importer.ImportMethod(typeof(Type).GetMethod("op_Equality")!);

        var routine = new MethodDefinition($"Of{_routines.Count}",
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(corlib.String, [declared.ToTypeSignature(false)]));
        var body = new CilMethodBody();
        routine.CilMethodBody = body;
        var il = body.Instructions;

        var present = new CilInstructionLabel();
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Brtrue, present);
        var fault = importer.ImportMethod(typeof(NullReferenceException).GetConstructor(Type.EmptyTypes)!);
        il.Add(CilOpCodes.Newobj, fault);
        il.Add(CilOpCodes.Throw);
        present.Instruction = il.Add(CilOpCodes.Nop);

        for (var at = 0; at < candidates.Count; at++)
        {
            if (at < candidates.Count - 1)
            {
                var next = new CilInstructionLabel();
                il.Add(CilOpCodes.Ldarg_0);
                il.Add(CilOpCodes.Callvirt, getType);
                il.Add(CilOpCodes.Ldtoken, candidates[at]);
                il.Add(CilOpCodes.Call, typeOf);
                il.Add(CilOpCodes.Call, same);
                il.Add(CilOpCodes.Brfalse, next);
                il.Add(CilOpCodes.Ldstr, NameOf(context.Names, candidates[at], full));
                il.Add(CilOpCodes.Ret);
                next.Instruction = il.Add(CilOpCodes.Nop);
                continue;
            }

            // The last class is the one left.
            il.Add(CilOpCodes.Ldstr, NameOf(context.Names, candidates[at], full));
            il.Add(CilOpCodes.Ret);
        }

        Holder(module).Methods.Add(routine);
        routine.Parameters.PullUpdatesFromMethodSignature();
        _routines[(declared, full)] = routine;

        return routine;
    }

    private static string NameOf(ProgramNames names, TypeDefinition type, bool full)
    {
        return full ? $"{RuntimeRenamer.Marker}.{names.Of(type)}" : names.Of(type);
    }

    // Returns true for a full name or text, false for a short name and null for any other call.
    private static bool? ReadsFullName(CilInstruction call)
    {
        if (call is not { OpCode.Code: CilCode.Call or CilCode.Callvirt, Operand: IMethodDescriptor callee }
            || callee.Signature is not { HasThis: true, ParameterTypes.Count: 0 })
            return null;

        var owner = callee.DeclaringType;
        return callee.Name?.Value switch
        {
            "ToString" when owner?.IsTypeOf("System", "Object") == true || owner?.IsTypeOf("System", "Type") == true
                => true,
            "get_FullName" when owner?.IsTypeOf("System", "Type") == true => true,
            "get_Name" when owner?.IsTypeOf("System", "Type") == true
                            || owner?.IsTypeOf("System.Reflection", "MemberInfo") == true => false,
            _ => null
        };
    }

    private static TypeDefinition? DeclaredTypeOf(CilInstruction requested, StackProducers stack)
    {
        return requested is { OpCode.Code: CilCode.Call or CilCode.Callvirt, Operand: IMethodDescriptor callee }
               && ReflectionSiteLowering.IsObjectGetType(callee)
               && stack.Find(requested, 0) is { } receiver
               && StackProducers.TypeOf(receiver, stack.Body) is TypeDefOrRefSignature
               {
                   Type: TypeDefinition { IsInterface: false, IsValueType: false } declared
               }
               && OwnDefinitions.FindType(declared) is not null
               && declared.GenericParameters.Count == 0
            ? declared
            : null;
    }

    private static TypeDefinition? OwnType(LiftedBody view, CilInstruction consumer, int depth, StackProducers stack)
    {
        if (ReflectionSiteLowering.OwnTypeof(view, consumer, depth) is var (type, _)) return type;

        return stack.Find(consumer, depth) is { } requested ? DeclaredTypeOf(requested, stack) : null;
    }

    private static bool IsTypeValue(CilInstruction instruction)
    {
        return instruction is { OpCode.Code: CilCode.Call or CilCode.Callvirt, Operand: IMethodDescriptor callee }
               && (ReflectionSiteLowering.IsObjectGetType(callee)
                   || ReflectionSiteLowering.IsGetTypeFromHandle(callee));
    }

    private static bool IsTextOnly(IMethodDescriptor callee)
    {
        return callee.DeclaringType is { } owner
               && TextOnly.Any(entry => owner.IsTypeOf(entry.Namespace, entry.Type) && callee.Name == entry.Member);
    }

    private static TypeDefinition Holder(ModuleDefinition module)
    {
        if (module.TopLevelTypes.FirstOrDefault(type => type.Namespace is null && type.Name == HolderName) is { } kept)
            return kept;

        var holder = new TypeDefinition(null, HolderName,
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed,
            module.CorLibTypeFactory.Object.Type);
        module.TopLevelTypes.Add(holder);

        return holder;
    }
}
