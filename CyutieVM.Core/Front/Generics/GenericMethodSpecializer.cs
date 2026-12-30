using AsmResolver.DotNet;
using AsmResolver.DotNet.Cloning;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Front.Generics;

/// <summary>
///     Builds a concrete <see cref="MethodDefinition" /> for a generic method <see cref="Instantiation" />.
/// </summary>
internal static class GenericMethodSpecializer
{
    public static MethodDefinition Specialize(Instantiation instantiation)
    {
        if (instantiation.Def is not MethodDefinition openDef)
            throw new InvalidOperationException(
                "Only a generic method instantiation can be specialized by GenericMethodSpecializer.");
        if (openDef.Signature is not { } openSignature)
            throw new InvalidOperationException(
                $"Generic method '{openDef.Name}' has no resolvable signature to specialize.");

        var module = openDef.DeclaringModule
                     ?? throw new InvalidOperationException(
                         $"Generic method '{openDef.Name}' has no declaring module.");
        var context = instantiation.Context;

        var cloner = new MemberCloner(module);
        cloner.Include(openDef);
        var clone = cloner.Clone().GetClonedMember(openDef);

        var returnType = openSignature.ReturnType.InstantiateGenericTypes(context);
        TypeSignature[] parameterTypes =
            [.. openSignature.ParameterTypes.Select(p => p.InstantiateGenericTypes(context))];
        clone.Signature = openSignature.HasThis
            ? MethodSignature.CreateInstance(returnType, parameterTypes)
            : MethodSignature.CreateStatic(returnType, parameterTypes);

        clone.GenericParameters.Clear();

        // PullUpdatesFromMethodSignature must run after the signature swap and before anything reads a parameter's
        // type.
        clone.Parameters.PullUpdatesFromMethodSignature();

        if (clone.CilMethodBody is { } body)
        {
            foreach (var local in body.LocalVariables)
                local.VariableType = local.VariableType.InstantiateGenericTypes(context);

            // The probe refuses the clone if a concrete call made this way cannot be lowered.
            foreach (var ins in body.Instructions)
                ins.Operand = GenericOperands.Instantiate(ins.Operand, context);
        }

        return clone;
    }
}
