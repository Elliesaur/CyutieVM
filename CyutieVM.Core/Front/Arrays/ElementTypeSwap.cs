using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Front.Arrays;

internal sealed class ElementTypeSwap
{
    private readonly TypeSignature _from;
    private readonly TypeSignature _to;

    private ElementTypeSwap(TypeSignature from, TypeSignature to)
    {
        _from = from;
        _to = to;
    }

    /// <summary>
    ///     Replaces the element type of a routine wherever it is an array element, a type argument or an instruction
    ///     operand.
    /// </summary>
    public static void Apply(MethodDefinition routine, TypeSignature from, TypeSignature to)
    {
        var swap = new ElementTypeSwap(from, to);

        // Only a type inside another type is replaced. A bare one such as a loop counter belongs to the routine.
        if (routine.Signature is { } signature)
        {
            routine.Signature = MethodSignature.CreateStatic(
                swap.Inside(signature.ReturnType), signature.ParameterTypes.Select(swap.Inside));
            routine.Parameters.PullUpdatesFromMethodSignature();
        }

        if (routine.CilMethodBody is not { } body) return;

        foreach (var local in body.LocalVariables) local.VariableType = swap.Inside(local.VariableType);
        foreach (var instruction in body.Instructions) instruction.Operand = swap.Operand(instruction.Operand);
    }

    private object? Operand(object? operand)
    {
        return operand switch
        {
            TypeSpecification { Signature: { } specified } => Element(specified).ToTypeDefOrRef(),
            ITypeDefOrRef type when SignatureComparer.Default.Equals(type, _from.ToTypeDefOrRef()) => _to.ToTypeDefOrRef(),
            MethodSpecification { Method: { } method, Signature: { } generic } =>
                new MethodSpecification(Member(method),
                    new GenericInstanceMethodSignature(generic.TypeArguments.Select(Element))),
            MemberReference member => Member(member),
            _ => operand
        };
    }

    private IMethodDefOrRef Member(IMethodDefOrRef method)
    {
        return method is MemberReference { Parent: TypeSpecification { Signature: { } owner } } member
            ? new MemberReference(Inside(owner).ToTypeDefOrRef(), member.Name, member.Signature as MemberSignature)
            : method;
    }

    private TypeSignature Element(TypeSignature type)
    {
        return SignatureComparer.Default.Equals(type, _from) ? _to : Inside(type);
    }

    private TypeSignature Inside(TypeSignature type)
    {
        return type switch
        {
            SzArrayTypeSignature array => new SzArrayTypeSignature(Element(array.BaseType)),
            GenericInstanceTypeSignature instance => new GenericInstanceTypeSignature(
                instance.GenericType, instance.IsValueType, [.. instance.TypeArguments.Select(Element)]),
            _ => type
        };
    }
}
