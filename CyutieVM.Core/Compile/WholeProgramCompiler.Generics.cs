using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core;

// A kept CLR body can still refer to a member of an open type through an instantiation.
public sealed partial class WholeProgramCompiler
{
    // An open type stays while a method that stays refers to it. A method of another open type stays only with its own
    // type. A class and its closure that refer to each other then dissolve together.
    private static List<MethodDefinition> OpenGenericMethods(
        IReadOnlySet<TypeDefinition> openTypes, IReadOnlyList<MethodDefinition> retained)
    {
        if (openTypes.Count == 0) return [];

        HashSet<TypeDefinition> named = new(ReferenceEqualityComparer.Instance);
        bool Stays(MethodDefinition method)
        {
            return method.DeclaringType is not { } owner || !openTypes.Contains(owner) || named.Contains(owner);
        }

        for (var grew = true; grew;)
        {
            grew = false;
            foreach (var open in openTypes)
                if (!named.Contains(open)
                    && retained.Any(method =>
                        !ReferenceEquals(method.DeclaringType, open) && Stays(method) && NamesOpenType(method, open)))
                    grew = named.Add(open);
        }

        return [.. retained.Where(method => !Stays(method))];
    }

    private static IReadOnlyList<MethodDefinition> OpenTypeMethods(
        IReadOnlySet<TypeDefinition> openTypes, IReadOnlyList<MethodDefinition> attempt)
    {
        if (openTypes.Count == 0) return [];

        return [.. attempt.Where(method => method.DeclaringType is { } owner && openTypes.Contains(owner))];
    }

    private static bool NamesOpenType(MethodDefinition method, TypeDefinition open)
    {
        if (method.Signature is { } signature
            && (ArrivesAt(signature.ReturnType, open)
                || signature.ParameterTypes.Any(parameter => ArrivesAt(parameter, open))))
            return true;

        if (method.CilMethodBody is not { } body) return false;

        foreach (var local in body.LocalVariables)
            if (ArrivesAt(local.VariableType, open))
                return true;

        foreach (var instruction in body.Instructions)
            switch (instruction.Operand)
            {
                case IMemberDescriptor member when DeclaresOn(member.DeclaringType, open):
                    return true;
                case ITypeDefOrRef named when DeclaresOn(named, open):
                    return true;
            }

        return false;
    }

    private static bool DeclaresOn(ITypeDescriptor? declaring, TypeDefinition open)
    {
        return declaring switch
        {
            TypeDefinition definition => ReferenceEquals(definition, open),
            TypeSpecification { Signature: { } signature } => ArrivesAt(signature, open),
            _ => false
        };
    }

    private static bool ArrivesAt(TypeSignature? signature, TypeDefinition open)
    {
        return signature switch
        {
            null => false,
            GenericInstanceTypeSignature generic =>
                ReferenceEquals(generic.GenericType, open)
                || SignatureComparer.Default.Equals(generic.GenericType, open)
                || generic.TypeArguments.Any(argument => ArrivesAt(argument, open)),
            TypeSpecificationSignature specification => ArrivesAt(specification.BaseType, open),
            TypeDefOrRefSignature named => ReferenceEquals(named.Type, open),
            _ => false
        };
    }
}
