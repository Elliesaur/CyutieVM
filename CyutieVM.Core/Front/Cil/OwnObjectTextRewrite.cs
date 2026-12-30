using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Front.Text;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Produces the text of program objects inside the program.</summary>
internal sealed class OwnObjectTextRewrite : IInputRewrite
{
    private const string ArrayTextsName = "ArrayTexts";

    private static readonly ConditionalWeakTable<MethodDefinition, object> Written = new();

    private static readonly HashSet<string> ArrayTextsWanted = new(StringComparer.Ordinal) { nameof(ArrayTexts.Of) };

    // Each of these members only writes an object's text and has a string overload.
    private static readonly (string Namespace, string Type, string Member)[] TextOnly =
    [
        ("System", "Console", "Write"), ("System", "Console", "WriteLine"),
        ("System.IO", "TextWriter", "Write"), ("System.IO", "TextWriter", "WriteLine"),
        ("System.Text", "StringBuilder", "Append")
    ];

    public void Apply(RewriteContext context)
    {
        var module = context.Module;
        var names = context.Names;
        HashSet<TypeDefinition> requested = new(ReferenceEqualityComparer.Instance);
        List<(MethodDefinition Method, CilInstruction Call)> written = [];
        List<(MethodDefinition Method, CilInstruction Call)> untyped = [];
        List<(MethodDefinition Method, CilInstruction Call, SzArrayTypeSignature Array)> arrays = [];
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
            if (method.CilMethodBody is { } body)
                Read(method, body, requested, written, untyped, arrays);

        if (arrays.Count > 0)
        {
            var texts = RoutineCloner.Add(module, ArrayTextsName, typeof(ArrayTexts), ArrayTextsWanted);
            foreach (var (method, call, array) in arrays) RewriteArrayTextCall(module, method, call, array, texts);
        }

        List<TypeDefinition> roots = untyped.Count == 0 ? [] : Roots(module, untyped[0].Method);
        requested.UnionWith(roots);
        Name(module, requested, names);

        foreach (var (method, call) in written)
            RewriteTextCall(module, method, call);

        if (roots.Count == 0) return;

        foreach (var (method, call) in untyped)
            RewriteAnyTextCall(module, method, call, roots);
    }

    /// <summary>Determines whether this rewrite wrote a text method. The framework never calls such a method.</summary>
    public static bool IsWrittenText(MethodDefinition method)
    {
        return Written.TryGetValue(method, out _);
    }

    private static void Read(
        MethodDefinition method,
        CilMethodBody body,
        HashSet<TypeDefinition> requested,
        List<(MethodDefinition Method, CilInstruction Call)> written,
        List<(MethodDefinition Method, CilInstruction Call)> untyped,
        List<(MethodDefinition Method, CilInstruction Call, SzArrayTypeSignature Array)> arrays)
    {
        StackProducers? stack = null;
        foreach (var instruction in body.Instructions)
        {
            if (instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)
                || instruction.Operand is not IMethodDescriptor callee)
                continue;

            var textOnly = IsTextOnly(callee);
            if (!textOnly && !IsObjectText(callee)) continue;

            stack ??= LiftedBody.Of(body).Stack;
            var producer = stack.Find(instruction, 0);
            if (textOnly && producer is not null && StackProducers.TypeOf(producer, body) is SzArrayTypeSignature array
                && IsExactFrameworkArray(array))
            {
                arrays.Add((method, instruction, array));
                continue;
            }

            if (ObjectOverrideSites.DeclaredClass(producer, method) is not { } declared)
            {
                if (textOnly && producer is not null
                             && StackProducers.TypeOf(producer, body)?.IsTypeOf("System", "Object") == true)
                    untyped.Add((method, instruction));

                continue;
            }

            if (!ObjectOverrideSites.IsRootedAtObject(declared)) continue;

            requested.Add(declared);
            if (textOnly) written.Add((method, instruction));
        }
    }

    // Every subclass of a requested class may be the runtime object. Each writes its own name unless its chain writes
    // its own text.
    private static void Name(ModuleDefinition module, HashSet<TypeDefinition> requested, ProgramNames names)
    {
        if (requested.Count == 0) return;

        List<TypeDefinition> named =
        [
            .. module.GetAllTypes().Where(type => type is { IsInterface: false, IsValueType: false }
                                                  && DispatchPlan.UserHierarchy(type).Any(requested.Contains)
                                                  && !DispatchPlan.UserHierarchy(type).Any(WritesText))
        ];
        var text = module.CorLibTypeFactory.String;
        foreach (var type in named)
        {
            var writes = new MethodDefinition("ToString",
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig,
                MethodSignature.CreateInstance(text));
            var body = new CilMethodBody();
            body.Instructions.Add(CilOpCodes.Ldstr, $"{RuntimeRenamer.Marker}.{names.Of(type)}");
            body.Instructions.Add(CilOpCodes.Ret);
            writes.CilMethodBody = body;
            type.Methods.Add(writes);
            Written.Add(writes, writes);
        }
    }

    // A null object writes nothing as with the object overload. The null test is a separate method to keep the call
    // site free of branches.
    private static void RewriteTextCall(ModuleDefinition module, MethodDefinition method, CilInstruction call)
    {
        var body = method.CilMethodBody!;
        var callee = (IMethodDescriptor)call.Operand!;
        var producer = LiftedBody.Of(body).Stack.Find(call, 0);
        var declared = ObjectOverrideSites.DeclaredClass(producer, method)!;

        body.Instructions.Insert(body.Instructions.IndexOf(call),
            new CilInstruction(CilOpCodes.Call, TextOf(module, declared)));
        call.Operand = StringOverload(module, callee);
        body.Instructions.CalculateOffsets();
    }

    // The framework writes an array as its type name and the build knows that name here.
    private static void RewriteArrayTextCall(ModuleDefinition module, MethodDefinition method, CilInstruction call,
        SzArrayTypeSignature array, TypeDefinition texts)
    {
        var body = method.CilMethodBody!;
        var callee = (IMethodDescriptor)call.Operand!;
        body.Instructions.InsertRange(body.Instructions.IndexOf(call),
        [
            new CilInstruction(CilOpCodes.Ldstr, array.FullName),
            new CilInstruction(CilOpCodes.Call, texts.Methods.First(one => one.Name == nameof(ArrayTexts.Of)))
        ]);
        call.Operand = StringOverload(module, callee);
        body.Instructions.CalculateOffsets();
    }

    private static MemberReference StringOverload(ModuleDefinition module, IMethodDescriptor callee)
    {
        return new MemberReference(callee.DeclaringType as IMemberRefParent, callee.Name,
            new MethodSignature(callee.Signature!.Attributes, callee.Signature.ReturnType,
                [module.CorLibTypeFactory.String]));
    }

    // Such an array has exactly its declared type and its name is the same at build and run time.
    private static bool IsExactFrameworkArray(SzArrayTypeSignature array)
    {
        return array.BaseType switch
        {
            CorLibTypeSignature corlib => corlib.ElementType is not (ElementType.Object or ElementType.TypedByRef),
            TypeDefOrRefSignature { Type: TypeReference reference } =>
                reference.DeclaringType is null
                && reference.ResolveDefinition() is { GenericParameters.Count: 0 } resolved
                && (resolved.IsValueType || resolved.IsSealed),
            _ => false
        };
    }

    private static MethodDefinition TextOf(ModuleDefinition module, TypeDefinition declared)
    {
        const string name = "TextOf";
        var text = module.CorLibTypeFactory.String;
        if (declared.Methods.FirstOrDefault(one => one.Name == name && Written.TryGetValue(one, out _)) is { } made)
            return made;

        var textOf = new MethodDefinition(name,
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(text, [declared.ToTypeSignature(false)]));
        var body = new CilMethodBody();
        var some = new CilInstruction(CilOpCodes.Ldarg_0);
        body.Instructions.AddRange(
        [
            new CilInstruction(CilOpCodes.Ldarg_0),
            new CilInstruction(CilOpCodes.Brtrue, new CilInstructionLabel(some)),
            new CilInstruction(CilOpCodes.Ldnull),
            new CilInstruction(CilOpCodes.Ret),
            some,
            new CilInstruction(CilOpCodes.Callvirt, new MemberReference(module.CorLibTypeFactory.Object.Type,
                "ToString", MethodSignature.CreateInstance(text))),
            new CilInstruction(CilOpCodes.Ret)
        ]);
        textOf.CilMethodBody = body;
        declared.Methods.Add(textOf);
        textOf.Parameters.PullUpdatesFromMethodSignature();
        Written.Add(textOf, textOf);

        return textOf;
    }

    // Returns the topmost classes below Object that cover every object the program makes. A generic class object is
    // refused because the engine cannot test for it.
    private static List<TypeDefinition> Roots(ModuleDefinition module, MethodDefinition site)
    {
        HashSet<TypeDefinition> roots = new(ReferenceEqualityComparer.Instance);
        foreach (var method in module.GetAllTypes().SelectMany(type => type.Methods))
            if (method.CilMethodBody is { } body)
                foreach (var instruction in body.Instructions)
                {
                    if (instruction is not { OpCode.Code: CilCode.Newobj, Operand: IMethodDescriptor constructor }
                        || (constructor.DeclaringType is TypeSpecification { Signature: { } instance }
                            && instance.NamesGenericParameter())
                        || OwnDefinitions.FindType(constructor.DeclaringType as ITypeDefOrRef) is not
                        {
                            IsValueType: false
                        } made
                        || !ObjectOverrideSites.IsRootedAtObject(made))
                        continue;

                    var root = DispatchPlan.UserHierarchy(made)[0];
                    if (root.GenericParameters.Count > 0)
                        throw new NotSupportedException(
                            $"'{site.FullName}' passes a value declared as object to a call that writes its text. An "
                            + $"object of the generic class '{root.FullName}' this program makes cannot be recognised "
                            + "there.");

                    roots.Add(root);
                }

        return [.. roots];
    }

    // Tests a value declared as object against each program class and writes the text of a match. Other values go to
    // the object overload.
    private static void RewriteAnyTextCall(
        ModuleDefinition module, MethodDefinition method, CilInstruction call, IReadOnlyList<TypeDefinition> roots)
    {
        var body = method.CilMethodBody!;
        var callee = (IMethodDescriptor)call.Operand!;
        var instructions = body.Instructions;
        instructions.ExpandMacros();

        var held = body.Declare(new CilLocalVariable(module.CorLibTypeFactory.Object));
        var objectText = new MemberReference(module.CorLibTypeFactory.Object.Type, "ToString",
            MethodSignature.CreateInstance(module.CorLibTypeFactory.String));
        var stringOverload = StringOverload(module, callee);

        var after = instructions[instructions.IndexOf(call) + 1];
        var host = new CilInstruction(CilOpCodes.Ldloc, held);
        List<CilInstruction> tests = [new(CilOpCodes.Stloc, held)];
        List<CilInstruction> texts = [];
        foreach (var root in roots)
        {
            var typed = body.Declare(new CilLocalVariable(root.ToTypeSignature(false)));
            var text = new CilInstruction(CilOpCodes.Ldloc, typed);
            tests.Add(new CilInstruction(CilOpCodes.Ldloc, held));
            tests.Add(new CilInstruction(CilOpCodes.Isinst, root));
            tests.Add(new CilInstruction(CilOpCodes.Stloc, typed));
            tests.Add(new CilInstruction(CilOpCodes.Ldloc, typed));
            tests.Add(new CilInstruction(CilOpCodes.Brtrue, new CilInstructionLabel(text)));
            texts.Add(text);
            texts.Add(new CilInstruction(CilOpCodes.Callvirt, objectText));
            texts.Add(new CilInstruction(call.OpCode, stringOverload));
            texts.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(after)));
        }

        tests.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(host)));
        texts.Add(host);
        instructions.InsertRange(instructions.IndexOf(call), [.. tests, .. texts]);
        instructions.OptimizeMacros();
    }

    internal static bool IsTextOnly(IMethodDescriptor callee)
    {
        return callee.Signature?.ParameterTypes is [{ } only] && only.IsTypeOf("System", "Object")
                                                              && callee.DeclaringType is { } owner
                                                              && TextOnly.Any(one =>
                                                                  owner.IsTypeOf(one.Namespace, one.Type)
                                                                  && callee.Name == one.Member);
    }

    private static bool IsObjectText(IMethodDescriptor callee)
    {
        return callee is { Name.Value: "ToString", Signature: { HasThis: true, ParameterTypes.Count: 0 } }
               && callee.DeclaringType?.IsTypeOf("System", "Object") == true;
    }

    private static bool WritesText(TypeDefinition type)
    {
        return type.Methods.Any(IsOwnText);
    }

    internal static bool IsOwnText(MethodDefinition method)
    {
        return method is
        {
            Name.Value: "ToString", IsStatic: false, IsVirtual: true, Signature.ParameterTypes.Count: 0
        };
    }
}
