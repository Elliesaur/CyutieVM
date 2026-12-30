using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using Echo.Ast;

namespace CyutieVM.Core.Front.Reflection;

/// <summary>
///     Recognizes the buffer and span csc emits for a <c>params</c> call to a framework method that takes a
///     <see cref="System.ReadOnlySpan{T}" />.
/// </summary>
internal static class InlineArrayIdiom
{
    private const string Helpers = "<PrivateImplementationDetails>";

    private const string ElementRef = "InlineArrayElementRef";

    private const string AsReadOnlySpan = "InlineArrayAsReadOnlySpan";

    public static bool IsElementRef(IMethodDescriptor? callee)
    {
        return Matches(callee, ElementRef);
    }

    public static bool IsAsReadOnlySpan(IMethodDescriptor? callee)
    {
        return Matches(callee, AsReadOnlySpan);
    }

    public static ITypeDefOrRef? ElementTypeOf(IMethodDescriptor? callee)
    {
        if (callee is not MethodSpecification { Signature: { } instantiation }) return null;
        if (instantiation.TypeArguments.Count != 2) return null;

        return instantiation.TypeArguments[1].ToTypeDefOrRef();
    }

    public static bool TryBufferAddress(Expression<CilInstruction>? expression, out CilLocalVariable? local)
    {
        local = null;
        if (expression is not InstructionExpression<CilInstruction> address) return false;
        if (address.Instruction.OpCode.Code is not (CilCode.Ldloca or CilCode.Ldloca_S)) return false;
        if (address.Instruction.Operand is not CilLocalVariable named) return false;

        local = named;
        return true;
    }

    public static bool TrySpan(
        Expression<CilInstruction>? expression,
        out CilLocalVariable? local,
        out int length,
        out ITypeDefOrRef? elementType)
    {
        local = null;
        length = 0;
        elementType = null;

        if (expression is not InstructionExpression<CilInstruction> call) return false;
        if (!IsAsReadOnlySpan(call.Instruction.Operand as IMethodDescriptor)) return false;
        if (call.Arguments.Count != 2) return false;
        if (!TryBufferAddress(call.Arguments[0], out local)) return false;
        if (call.Arguments[1] is not InstructionExpression<CilInstruction> count) return false;
        if (!RvaFieldInit.TryConstantInt32(count.Instruction, out length)) return false;

        elementType = ElementTypeOf(call.Instruction.Operand as IMethodDescriptor);
        return elementType is not null;
    }

    public static bool TryElementStore(
        InstructionExpression<CilInstruction> expression,
        out CilLocalVariable? local,
        out int index,
        out Expression<CilInstruction>? value)
    {
        local = null;
        index = 0;
        value = null;

        if (!IsStore(expression.Instruction.OpCode.Code)) return false;
        if (expression.Arguments.Count != 2) return false;
        if (expression.Arguments[0] is not InstructionExpression<CilInstruction> slot) return false;
        if (!IsElementRef(slot.Instruction.Operand as IMethodDescriptor)) return false;
        if (slot.Arguments.Count != 2) return false;
        if (!TryBufferAddress(slot.Arguments[0], out local)) return false;
        if (slot.Arguments[1] is not InstructionExpression<CilInstruction> at) return false;
        if (!RvaFieldInit.TryConstantInt32(at.Instruction, out index)) return false;

        value = expression.Arguments[1];
        return true;
    }

    public static bool TryZero(InstructionExpression<CilInstruction> expression, out CilLocalVariable? local)
    {
        local = null;
        if (expression.Instruction.OpCode.Code != CilCode.Initobj) return false;
        if (expression.Arguments.Count != 1) return false;

        return TryBufferAddress(expression.Arguments[0], out local);
    }

    public static IReadOnlyDictionary<CilLocalVariable, int> CountAddressesTaken(
        IEnumerable<Statement<CilInstruction>> statements)
    {
        var taken = new Dictionary<CilLocalVariable, int>();
        foreach (var statement in statements)
        foreach (var node in statement.GetAllNodes())
        {
            if (node is not InstructionExpression<CilInstruction> expression) continue;
            if (expression.Instruction.OpCode.Code is not (CilCode.Ldloca or CilCode.Ldloca_S)) continue;
            if (expression.Instruction.Operand is not CilLocalVariable local) continue;

            taken[local] = taken.GetValueOrDefault(local) + 1;
        }

        return taken;
    }

    private static bool IsStore(CilCode code)
    {
        return code is CilCode.Stind_Ref or CilCode.Stind_I or CilCode.Stind_I1 or CilCode.Stind_I2
            or CilCode.Stind_I4 or CilCode.Stind_I8 or CilCode.Stind_R4 or CilCode.Stind_R8
            or CilCode.Stobj;
    }

    private static bool Matches(IMethodDescriptor? callee, string name)
    {
        if (callee is null) return false;
        if (callee.Name?.ToString() != name) return false;
        if (callee.DeclaringType?.Name != Helpers) return false;
        if (callee is not MethodSpecification { Signature.TypeArguments.Count: 2 }) return false;

        return callee.Signature is { ParameterTypes.Count: 2 };
    }
}
