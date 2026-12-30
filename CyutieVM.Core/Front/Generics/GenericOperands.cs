using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Front.Generics;

internal static class GenericOperands
{
    public static object? Instantiate(object? operand, GenericContext context)
    {
        return Retype(operand, type => type.InstantiateGenericTypes(context));
    }

    /// <summary>
    ///     Returns the operand with its constructed types passed through a mapping. An operand without any is returned
    ///     unchanged.
    /// </summary>
    public static object? Retype(object? operand, Func<TypeSignature, TypeSignature> map)
    {
        return operand switch
        {
            TypeSpecification { Signature: { } type } => map(type).ToTypeDefOrRef(),
            MethodSpecification { Method: { } method, Signature: { } generic } => new MethodSpecification(
                method is MemberReference reference ? OnRetypedOwner(reference, map) : method,
                new GenericInstanceMethodSignature(generic.TypeArguments.Select(map))),
            MemberReference member => OnRetypedOwner(member, map),
            _ => operand
        };
    }

    // A member's signature refers to its owner's parameters as placeholders. Only the owner is retyped.
    private static MemberReference OnRetypedOwner(MemberReference member, Func<TypeSignature, TypeSignature> map)
    {
        return member.Parent is TypeSpecification { Signature: { } owner }
            ? new MemberReference(map(owner).ToTypeDefOrRef(), member.Name, member.Signature as MemberSignature)
            : member;
    }
}
