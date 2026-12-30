using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Compile.Injection.Extensions;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Reports every reference an injected body still makes to a type the copy no longer declares.</summary>
internal sealed class InjectedResidue : IProtectionStage
{
    public string Name => "residue check";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        var declared = injected.SelfAndNested().ToList();

        var module = injected.Count > 0 ? injected[0].DeclaringModule : null;
        if (module is null) return injected;

        // The module is checked because a removed type is dropped from the injected list too.
        var live = new HashSet<TypeDefinition>(
            module.GetAllTypes(), ReferenceEqualityComparer.Instance);

        List<string> residue = [];

        void Seen(TypeSignature? type, string where)
        {
            foreach (var named in TypesMentionedBy(type))
                if (!live.Contains(named))
                    residue.Add($"{where} names {named.FullName}");
        }

        // The base and interfaces are checked before the members. A type that refers to a missing row is refused even
        // if no body of it does.
        foreach (var type in declared)
        {
            if (type.BaseType is TypeDefinition based && !live.Contains(based))
                residue.Add($"{type.Name} derives from {based.FullName}");

            foreach (var contract in type.Interfaces)
                if (contract.Interface is TypeDefinition named && !live.Contains(named))
                    residue.Add($"{type.Name} implements {named.FullName}");
        }

        foreach (var type in declared)
        foreach (var method in type.Methods)
        {
            var where = $"{type.Name}::{method.Name}";

            if (method.Signature is { } signature)
            {
                Seen(signature.ReturnType, $"{where}'s return");
                foreach (var parameter in signature.ParameterTypes) Seen(parameter, $"{where}'s parameter");
            }

            if (method.CilMethodBody is not { } body) continue;

            foreach (var local in body.LocalVariables) Seen(local.VariableType, $"{where}'s local");

            foreach (var instruction in body.Instructions)
                switch (instruction.Operand)
                {
                    case ITypeDefOrRef operand:
                        Seen(operand.ToTypeSignature(false), $"{where}'s operand");
                        break;
                    case MemberReference { Signature: MethodSignature reference }:
                        Seen(reference.ReturnType, $"{where}'s callee return");
                        foreach (var parameter in reference.ParameterTypes)
                            Seen(parameter, $"{where}'s callee parameter");
                        break;
                    case MethodDefinition { Signature: { } callee }:
                        Seen(callee.ReturnType, $"{where}'s callee return");
                        foreach (var parameter in callee.ParameterTypes)
                            Seen(parameter, $"{where}'s callee parameter");
                        break;
                    case FieldDefinition { Signature: { } held }:
                        Seen(held.FieldType, $"{where}'s field");
                        break;
                }
        }

        if (residue.Count > 0)
            throw new NotSupportedException(
                "The injected copy names types it no longer declares. A stage removed what a later stage went on to "
                + "name: " + string.Join("; ", residue.Distinct().Take(12))
                + $" ({residue.Distinct().Count()} in all).");

        return injected;
    }

    private static IEnumerable<TypeDefinition> TypesMentionedBy(TypeSignature? type)
    {
        switch (type)
        {
            case null:
                yield break;
            case TypeDefOrRefSignature { Type: TypeDefinition definition }:
                yield return definition;
                break;
            case ByReferenceTypeSignature byRef:
                foreach (var inner in TypesMentionedBy(byRef.BaseType)) yield return inner;
                break;
            case PointerTypeSignature pointer:
                foreach (var inner in TypesMentionedBy(pointer.BaseType)) yield return inner;
                break;
            case ArrayBaseTypeSignature array:
                foreach (var inner in TypesMentionedBy(array.BaseType)) yield return inner;
                break;
            case GenericInstanceTypeSignature generic:
            {
                foreach (var argument in generic.TypeArguments)
                foreach (var inner in TypesMentionedBy(argument))
                    yield return inner;

                break;
            }
        }
    }
}
