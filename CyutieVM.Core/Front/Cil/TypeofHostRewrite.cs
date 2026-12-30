using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Rewrites each <c>typeof</c> that reaches the framework into the host's own construction of the type.
/// </summary>
internal sealed class TypeofHostRewrite : IInputRewrite
{
    /// <summary>Rewrites the sites of a module that reach anything other than a type equality.</summary>
    public void Apply(RewriteContext context)
    {
        var module = context.Module;

        List<(CilMethodBody Body, List<int> Sites)> found = [];
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            var reaching = ReachingSites(module, body.Instructions);
            if (reaching.Count > 0) found.Add((body, reaching));
        }

        if (found.Count == 0) return;

        var importer = module.DefaultImporter;
        foreach (var (body, sites) in found)
        {
            foreach (var site in sites.OrderByDescending(index => index))
                Rewrite(module, importer, body.Instructions, site);

            body.SizeBranches();
        }

        var equals = importer.ImportMethod(
            typeof(object).GetMethod(nameof(object.Equals), [typeof(object), typeof(object)])
            ?? throw new InvalidOperationException("Object.Equals(object, object) was not found."));
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
            if (method.CilMethodBody is { } body)
            {
                var length = body.Instructions.Count;
                ReplaceEquality(body.Instructions, equals);
                if (body.Instructions.Count != length) body.SizeBranches();
            }
    }

    private static void ReplaceEquality(CilInstructionCollection instructions, IMethodDescriptor equals)
    {
        for (var index = instructions.Count - 1; index >= 1; index--)
        {
            if (!IsEquality(instructions[index])) continue;

            var previous = instructions[index - 1];
            if (IsGetType(previous)) continue;
            if (previous is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor named } && IsGetTypeFromHandle(named))
                continue;

            var negated = ((IMethodDescriptor)instructions[index].Operand!).Name?.ToString() == "op_Inequality";
            instructions[index].ReplaceWith(CilOpCodes.Call, equals);
            if (negated)
                instructions.InsertRange(index + 1,
                [
                    new CilInstruction(CilOpCodes.Ldc_I4_0),
                    new CilInstruction(CilOpCodes.Ceq)
                ]);
        }
    }

    private static List<int> ReachingSites(ModuleDefinition module, CilInstructionCollection instructions)
    {
        List<int> sites = [];
        for (var index = 0; index + 1 < instructions.Count; index++)
        {
            if (TypeofType(instructions, index) is not { } type) continue;
            if (IsCompared(instructions, index)) continue;
            if (!IsConstructible(module, type)) continue;

            sites.Add(index);
        }

        return sites;
    }

    internal static ITypeDefOrRef? TypeofType(CilInstructionCollection instructions, int index)
    {
        if (index + 1 >= instructions.Count) return null;
        if (instructions[index].OpCode.Code != CilCode.Ldtoken || instructions[index].Operand is not ITypeDefOrRef type)
            return null;

        return instructions[index + 1] is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor named }
               && IsGetTypeFromHandle(named)
            ? type
            : null;
    }

    private static bool IsGetTypeFromHandle(IMethodDescriptor callee)
    {
        return callee.Name?.ToString() == "GetTypeFromHandle" && callee.DeclaringType?.IsTypeOf("System", "Type") == true;
    }

    private static bool IsEquality(CilInstruction instruction)
    {
        return instruction is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor callee }
               && callee.DeclaringType?.IsTypeOf("System", "Type") == true
               && callee.Name?.ToString() is "op_Equality" or "op_Inequality";
    }

    private static bool IsGetType(CilInstruction instruction)
    {
        return instruction.OpCode.Code is CilCode.Call or CilCode.Callvirt
               && instruction.Operand is IMethodDescriptor { Name: { } name } callee
               && name.ToString() == "GetType"
               && callee.DeclaringType?.IsTypeOf("System", "Object") == true;
    }

    internal static bool IsCompared(CilInstructionCollection instructions, int index)
    {
        var after = index + 2;
        if (after >= instructions.Count) return false;

        if (IsEquality(instructions[after]))
        {
            if (index == 0) return false;

            var previous = instructions[index - 1];

            return IsGetType(previous)
                   || (previous is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor before }
                       && IsGetTypeFromHandle(before));
        }

        if (TypeofType(instructions, after) is not null && after + 2 < instructions.Count)
            return IsEquality(instructions[after + 2]);

        return after + 2 < instructions.Count
               && IsGetType(instructions[after + 1])
               && IsEquality(instructions[after + 2])
               && (instructions[after].IsLdarg() || instructions[after].IsLdloc());
    }

    private static bool IsConstructible(ModuleDefinition module, ITypeDefOrRef type)
    {
        return SignatureOf(module, type) is { } signature && IsHostObject(module, signature);
    }

    private static TypeSignature? SignatureOf(ModuleDefinition module, ITypeDefOrRef type)
    {
        if (type is TypeSpecification { Signature: { } specified }) return specified;

        type.Resolve(module.RuntimeContext, out var definition);

        return definition is null ? null : type.ToTypeSignature(definition.IsValueType);
    }

    private static bool IsHostObject(ModuleDefinition module, TypeSignature signature)
    {
        switch (signature)
        {
            case CorLibTypeSignature corlib:
                return corlib.ElementType is not (ElementType.Void or ElementType.TypedByRef);
            case SzArrayTypeSignature array:
                return IsHostObject(module, array.BaseType);
            case GenericInstanceTypeSignature generic:
                return IsDeclaredElsewhere(module, generic.GenericType)
                       && generic.TypeArguments.All(argument => IsHostObject(module, argument));
            case TypeDefOrRefSignature named:
                return IsDeclaredElsewhere(module, named.Type);
            default:
                return false;
        }
    }

    private static bool IsDeclaredElsewhere(ModuleDefinition module, ITypeDefOrRef type)
    {
        if (type is TypeDefinition) return false;

        type.Resolve(module.RuntimeContext, out var definition);

        return definition is not null && definition.DeclaringModule != module && !definition.IsByRefLike;
    }

    private static void Rewrite(
        ModuleDefinition module, ReferenceImporter importer, CilInstructionCollection instructions, int index)
    {
        var element = SignatureOf(module, (ITypeDefOrRef)instructions[index].Operand!)
                      ?? throw new InvalidOperationException("A site was chosen over a type that does not resolve.");

        var listed = new GenericInstanceTypeSignature(
            importer.ImportType(typeof(List<>)), false, [importer.ImportTypeSignature(element)]);
        var constructor = new MemberReference(
            listed.ToTypeDefOrRef(),
            ".ctor",
            MethodSignature.CreateInstance(module.CorLibTypeFactory.Void));
        var typeOfObject = importer.ImportMethod(
            typeof(object).GetMethod(nameof(object.GetType), Type.EmptyTypes)
            ?? throw new InvalidOperationException("Object.GetType() was not found."));
        var arguments = importer.ImportMethod(
            typeof(Type).GetMethod(nameof(Type.GetGenericArguments), Type.EmptyTypes)
            ?? throw new InvalidOperationException("Type.GetGenericArguments() was not found."));

        instructions[index].ReplaceWith(CilOpCodes.Newobj, constructor);
        instructions[index + 1].ReplaceWith(CilOpCodes.Callvirt, typeOfObject);
        instructions.InsertRange(index + 2,
        [
            new CilInstruction(CilOpCodes.Callvirt, arguments),
            new CilInstruction(CilOpCodes.Ldc_I4_0),
            new CilInstruction(CilOpCodes.Ldelem_Ref)
        ]);
    }
}
