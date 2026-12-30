using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Front.Generics;

// The compile specializes generic methods after this rewrite. A generic method that uses a replaced instantiation is
// specialized here to have its body rewritten like any other.
internal sealed partial class ConstructedTypeCloner
{
    // A method that instantiates itself with ever larger arguments would be specialized without end.
    private const int MostSpecialized = 256;

    private readonly Dictionary<string, MethodDefinition> _specialized = [];
    private readonly Queue<(TypeDefinition Owner, MethodDefinition Method)> _pendingMethods = new();

    private MethodDefinition? Specialized(MethodDefinition open, List<TypeSignature> arguments)
    {
        if (open is not { IsVirtual: false, CilMethodBody: not null, DeclaringType: { GenericParameters.Count: 0 } owner }
            || !ReferenceEquals(open.DeclaringModule, _module)
            || !arguments.All(Concrete))
            return null;

        var key = $"{open.FullName}<{string.Join(',', arguments.Select(argument => argument.FullName))}>";
        if (_specialized.TryGetValue(key, out var known)) return known;

        var instantiation = new Instantiation(open, arguments);
        if (_specialized.Count >= MostSpecialized
            || !Mentions(open).Any(named => named.InstantiateGenericTypes(instantiation.Context) is var used
                                            && Changed(used, MapType(used))))
            return null;

        var concrete = GenericMethodSpecializer.Specialize(instantiation);
        foreach (var instruction in concrete.CilMethodBody!.Instructions)
            if (Instantiated(instruction.Operand, instantiation.Context) is { } member)
                instruction.Operand = member;

        _specialized[key] = concrete;
        _pendingMethods.Enqueue((owner, concrete));

        return concrete;
    }

    // The specializer leaves members over the method's own parameters unsubstituted. The rewrite can only replace a
    // member with a concrete owner.
    private static object? Instantiated(object? operand, GenericContext context)
    {
        switch (operand)
        {
            case MemberReference { Parent: TypeSpecification { Signature: { } owner } } member
                when owner.InstantiateGenericTypes(context) is var concrete && Changed(owner, concrete):
                return new MemberReference(concrete.ToTypeDefOrRef(), member.Name, member.Signature as MemberSignature);

            case MethodSpecification { Method: { } method, Signature: { } instance }:
                var arguments = instance.TypeArguments.Select(argument => argument.InstantiateGenericTypes(context))
                    .ToList();
                var owned = Instantiated(method, context) as IMethodDefOrRef;

                return owned is null && !arguments.Zip(instance.TypeArguments).Any(pair => Changed(pair.Second, pair.First))
                    ? null
                    : new MethodSpecification(owned ?? method, new GenericInstanceMethodSignature(arguments));

            default:
                return null;
        }
    }

    private static IEnumerable<TypeSignature> Mentions(MethodDefinition open)
    {
        IEnumerable<TypeSignature> named = [open.Signature!.ReturnType, .. open.Signature.ParameterTypes];
        if (open.CilMethodBody is not { } body) return named;

        return named.Concat(body.LocalVariables.Select(local => local.VariableType))
            .Concat(body.Instructions.SelectMany(instruction => OperandTypes(instruction.Operand)));
    }

    private static IEnumerable<TypeSignature> OperandTypes(object? operand)
    {
        return operand switch
        {
            TypeSpecification { Signature: { } type } => [type],
            MethodSpecification { Signature: { } instance } specification =>
                [.. instance.TypeArguments, .. OperandTypes(specification.Method)],
            IMemberDescriptor { DeclaringType: TypeSpecification { Signature: { } owner } } => [owner],
            _ => []
        };
    }
}
