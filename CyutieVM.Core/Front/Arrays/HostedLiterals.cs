using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Front.Arrays;

/// <summary>
///     Finds the array literals that nothing reaches except the array of objects they are stored into. The host may own
///     them from the start.
/// </summary>
internal static class HostedLiterals
{
    private const string Initializes = "InitializeArray";

    public static IEnumerable<SzArrayTypeSignature> In(CilMethodBody body)
    {
        var stack = LiftedBody.Of(body).Stack;
        foreach (var store in body.Instructions.Where(one => one.OpCode.Code == CilCode.Stelem_Ref))
            if (Stored(store, stack) is { } literal)
                yield return literal;
    }

    /// <summary>
    ///     Returns the type of the literal a store writes into an array. It is <c>null</c> when anything besides its
    ///     initialisation and this store reaches the literal.
    /// </summary>
    public static SzArrayTypeSignature? Stored(CilInstruction store, StackProducers stack)
    {
        if (store.OpCode.Code != CilCode.Stelem_Ref
            || stack.Find(store, 0) is not { OpCode.Code: CilCode.Newarr, Operand: ITypeDefOrRef element } made
            || !OnlyInitialises(made, store, stack))
            return null;

        return element.ToTypeSignature(element.ResolveDefinition() is { IsValueType: true }).MakeSzArrayType();
    }

    private static bool OnlyInitialises(CilInstruction made, CilInstruction store, StackProducers stack)
    {
        if (stack.Consumers(made) is not { } uses) return false;

        foreach (var use in uses)
        {
            var initialises = use switch
            {
                { Instruction.OpCode.Code: CilCode.Dup } => OnlyInitialises(use.Instruction, store, stack),
                { Depth: 0 } when ReferenceEquals(use.Instruction, store) => true,
                { Depth: 1, Instruction: { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor called } } =>
                    called.Name == Initializes
                    && called.DeclaringType?.IsTypeOf("System.Runtime.CompilerServices", "RuntimeHelpers") == true,
                { Depth: 2 } => IsElementStore(use.Instruction),
                _ => false
            };

            if (!initialises) return false;
        }

        return true;
    }

    private static bool IsElementStore(CilInstruction instruction)
    {
        return instruction.OpCode.Code is CilCode.Stelem or CilCode.Stelem_I or CilCode.Stelem_I1 or CilCode.Stelem_I2
            or CilCode.Stelem_I4 or CilCode.Stelem_I8 or CilCode.Stelem_R4 or CilCode.Stelem_R8 or CilCode.Stelem_Ref;
    }
}
