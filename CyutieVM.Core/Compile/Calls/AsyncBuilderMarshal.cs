using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Front.Metadata;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Recognizes the async builder calls whose byref operands can be passed to the host.</summary>
internal static class AsyncBuilderMarshal
{
    /// <summary>The dispatch slot used to resume a state machine.</summary>
    public const int ResumeSlot = 0;

    private const string StateMachineInterface = "IAsyncStateMachine";

    private const string StateMachineNamespace = "System.Runtime.CompilerServices";

    private const string Resumption = "MoveNext";

    private const string BuilderNamespace = "System.Runtime.CompilerServices";

    private const string BuilderPrefix = "Async";

    private const string BuilderSuffix = "MethodBuilder";

    public static bool IsBuilder(ITypeDescriptor? declaring)
    {
        if (FrameworkTypes.OpenType(declaring) is not { } type) return false;

        return type.Namespace?.Value == BuilderNamespace
               && type.Name?.Value is { } name
               && name.StartsWith(BuilderPrefix, StringComparison.Ordinal)
               && name.Contains(BuilderSuffix, StringComparison.Ordinal);
    }

    /// <summary>Determines whether a state machine tells its builder by a call that it is done.</summary>
    public static bool Finishes(IMethodDescriptor callee)
    {
        return callee.Name?.Value is "SetResult" or "SetException" or "Complete" && IsBuilder(callee.DeclaringType);
    }

    /// <summary>Determines whether a call passes a state machine that the host has to hold.</summary>
    public static bool NeedsHolder(IMethodDescriptor? callee)
    {
        if (callee is null) return false;
        if (!IsBuilder(callee.DeclaringType)) return false;
        if (callee.Signature is not { } signature) return false;

        var generics = new AsmResolver.DotNet.Signatures.GenericContext(
            (callee.DeclaringType as TypeSpecification)?.Signature as GenericInstanceTypeSignature,
            (callee as MethodSpecification)?.Signature);

        foreach (var parameter in signature.ParameterTypes)
            if (OperandOf(parameter.InstantiateGenericTypes(generics)) == AsyncBuilderOperand.StateMachine)
                return true;

        return false;
    }

    public static AsyncBuilderOperand OperandOf(TypeSignature? parameter)
    {
        if (parameter is not ByReferenceTypeSignature reference) return AsyncBuilderOperand.Ordinary;

        if (IsStateMachine(reference.BaseType)) return AsyncBuilderOperand.StateMachine;

        // A reference needs no holder. A type of this module that is not a state machine is a dissolved object.
        return reference.BaseType is not TypeDefOrRefSignature { Type: TypeDefinition }
               && reference.BaseType.IsValueType
            ? AsyncBuilderOperand.HostValue
            : AsyncBuilderOperand.Ordinary;
    }

    public static MethodDefinition? ResumptionOf(TypeDefinition machine)
    {
        // An implementation row still binds the slot after a protect renames the method.
        foreach (var implementation in machine.MethodImplementations)
            if (implementation is { Body: MethodDefinition body, Declaration: { } declared }
                && declared.Name?.Value == Resumption
                && declared.DeclaringType?.IsTypeOf(StateMachineNamespace, StateMachineInterface) == true)
                return body;

        return machine.Methods.FirstOrDefault(method => method.Name?.Value == Resumption && method.Parameters.Count == 0);
    }

    /// <summary>Determines whether a type is a class state machine of this module.</summary>
    public static bool IsStateMachine(TypeSignature? type)
    {
        return Declares(type, out var declared) && !declared.IsValueType;
    }

    public static bool IsStateMachineByValue(TypeSignature? type)
    {
        return Declares(type, out var declared) && declared.IsValueType;
    }

    private static bool Declares(TypeSignature? type, out TypeDefinition declared)
    {
        declared = null!;
        if (type is not TypeDefOrRefSignature { Type: TypeDefinition definition }) return false;

        foreach (var implemented in definition.Interfaces)
            if (implemented.Interface?.Name?.ToString() == StateMachineInterface)
            {
                declared = definition;

                return true;
            }

        return false;
    }
}
