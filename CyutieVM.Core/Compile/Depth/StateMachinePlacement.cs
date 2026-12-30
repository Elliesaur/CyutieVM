using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Compile.Depth;

/// <summary>Reads the state machine a method starts and the level it runs at.</summary>
internal static class StateMachinePlacement
{
    private const string AttributeSuffix = "StateMachineAttribute";

    public static bool Starts(MethodDefinition method)
    {
        foreach (var attribute in method.CustomAttributes)
            if (Names(attribute))
                return true;

        return false;
    }

    public static TypeDefinition? MachineOf(MethodDefinition method, ModuleDefinition module)
    {
        foreach (var attribute in method.CustomAttributes)
        {
            if (!Names(attribute)) continue;
            if (attribute.Signature is not { } signature) continue;

            foreach (var argument in signature.FixedArguments)
                if (DefinitionOf(argument.Element as TypeSignature, module) is { } machine)
                    return machine;
        }

        return null;
    }

    public static bool Returns(MethodDefinition method, TypeDefinition machine)
    {
        if (method.Signature?.ReturnType is not { } returned) return false;

        foreach (var implemented in machine.Interfaces)
            if (SignatureComparer.Default.Equals(implemented.Interface, returned))
                return true;

        return false;
    }

    public static IReadOnlyDictionary<TypeDefinition, int> Levels(
        IReadOnlyDictionary<MethodDefinition, int> granted, ModuleDefinition module)
    {
        var levels = new Dictionary<TypeDefinition, int>(ReferenceEqualityComparer.Instance);
        foreach (var (method, level) in granted)
            if (MachineOf(method, module) is { } machine)
                levels[machine] = level;

        return levels;
    }

    private static bool Names(CustomAttribute attribute)
    {
        return attribute.Constructor?.DeclaringType?.Name?.ToString()
            ?.EndsWith(AttributeSuffix, StringComparison.Ordinal) == true;
    }

    private static TypeDefinition? DefinitionOf(TypeSignature? type, ModuleDefinition module)
    {
        switch (type)
        {
            case null:
                return null;
            case TypeDefOrRefSignature { Type: TypeDefinition declared }:
                return declared;
            case GenericInstanceTypeSignature { GenericType: TypeDefinition generic }:
                return generic;
        }

        foreach (var candidate in module.GetAllTypes())
            if (SignatureComparer.Default.Equals(candidate, type))
                return candidate;

        return null;
    }
}
