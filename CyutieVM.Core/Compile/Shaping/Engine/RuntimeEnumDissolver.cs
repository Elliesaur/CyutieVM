using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Injection.Extensions;

namespace CyutieVM.Core.Compile.Shaping.Engine;

internal sealed class RuntimeEnumDissolver : IProtectionStage
{
    public string Name => "enum dissolver";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        return Dissolve(injected);
    }

    public static IReadOnlyList<TypeDefinition> Dissolve(IReadOnlyList<TypeDefinition> injected)
    {
        var owned = injected.SelfAndNested().ToList();
        var underlying = new Dictionary<TypeDefinition, TypeSignature>(ReferenceEqualityComparer.Instance);
        foreach (var type in owned)
            if (type.IsEnum && type.GetEnumUnderlyingType() is { } scalar)
                underlying[type] = scalar;

        if (underlying.Count == 0) return injected;

        // Mentions are rewritten in the whole module because an earlier stage moves a method out of its type and a
        // later one puts it back.
        var all = owned[0].DeclaringModule is { } module
            ? module.GetAllTypes().ToList()
            : owned;

        // Checked before anything is rewritten because a shape this cannot rewrite makes a row stay. A signature must
        // not refer to the integer while that row remains.
        foreach (var type in all)
        foreach (var method in type.Methods)
            if (method.CilMethodBody is { } body)
                foreach (var instruction in body.Instructions)
                    if (!CanRewrite(instruction, underlying))
                        return injected;

        foreach (var type in all)
        {
            foreach (var field in type.Fields)
                if (field.Signature is { } signature)
                    field.Signature = new FieldSignature(
                        signature.Attributes, Substitute(signature.FieldType, underlying));

            foreach (var method in type.Methods)
            {
                if (method.Signature is { } signature)
                    method.Signature = new MethodSignature(
                        signature.Attributes,
                        Substitute(signature.ReturnType, underlying),
                        signature.ParameterTypes.Select(p => Substitute(p, underlying)))
                    {
                        GenericParameterCount = signature.GenericParameterCount
                    };

                if (method.CilMethodBody is not { } body) continue;
                foreach (var local in body.LocalVariables)
                    local.VariableType = Substitute(local.VariableType, underlying);
                foreach (var instruction in body.Instructions)
                    Rewrite(instruction, underlying);
            }
        }

        // Only the injected copy's properties are cleared. Their parameters are read from the signature and nothing
        // else follows the definitions. A written program's properties stay because the program declared them.
        foreach (var type in owned) type.Properties.Clear();

        foreach (var (type, _) in underlying)
            if (type.DeclaringType is { } parent)
                parent.NestedTypes.Remove(type);
            else
                type.DeclaringModule?.TopLevelTypes.Remove(type);

        return [.. injected.Where(t => !underlying.ContainsKey(t))];
    }

    private static bool CanRewrite(
        CilInstruction instruction, IReadOnlyDictionary<TypeDefinition, TypeSignature> underlying)
    {
        return instruction.OpCode.Code != CilCode.Ldtoken
               || instruction.Operand is not ITypeDefOrRef token
               || token is not TypeDefinition definition
               || !underlying.ContainsKey(definition);
    }

    private static void Rewrite(
        CilInstruction instruction, IReadOnlyDictionary<TypeDefinition, TypeSignature> underlying)
    {
        switch (instruction.Operand)
        {
            case TypeDefinition definition when underlying.ContainsKey(definition):
                instruction.Operand = Substitute(definition.ToTypeSignature(true), underlying).ToTypeDefOrRef();
                break;
            case MethodSpecification { Signature: { } specification } specialized:
                specialized.Signature = new GenericInstanceMethodSignature(
                    specification.TypeArguments.Select(a => Substitute(a, underlying)));
                break;
            case MemberReference { Signature: MethodSignature reference } member:
                member.Signature = new MethodSignature(
                    reference.Attributes,
                    Substitute(reference.ReturnType, underlying),
                    reference.ParameterTypes.Select(p => Substitute(p, underlying)))
                {
                    GenericParameterCount = reference.GenericParameterCount
                };
                break;
        }
    }

    private static TypeSignature Substitute(
        TypeSignature type, IReadOnlyDictionary<TypeDefinition, TypeSignature> underlying)
    {
        switch (type)
        {
            case TypeDefOrRefSignature { Type: TypeDefinition definition }
                when underlying.TryGetValue(definition, out var scalar):
                return scalar;
            case ByReferenceTypeSignature byRef:
                return Substitute(byRef.BaseType, underlying).MakeByReferenceType();
            case PointerTypeSignature pointer:
                return Substitute(pointer.BaseType, underlying).MakePointerType();
            case SzArrayTypeSignature array:
                return Substitute(array.BaseType, underlying).MakeSzArrayType();
            case GenericInstanceTypeSignature generic:
            {
                var arguments = generic.TypeArguments.Select(a => Substitute(a, underlying)).ToArray();
                return generic.GenericType.MakeGenericInstanceType(generic.IsValueType, arguments);
            }

            default:
                return type;
        }
    }
}
