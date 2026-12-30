using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Front.Cil;
using Echo.Ast;
using Echo.Code;

namespace CyutieVM.Core.Front.Reflection;

/// <summary>Recognizes the array construction csc emits for a <c>params</c> call.</summary>
internal static class HostArrayArgument
{
    private static readonly HashSet<CilCode> ElementStores =
    [
        CilCode.Stelem, CilCode.Stelem_I, CilCode.Stelem_I1, CilCode.Stelem_I2, CilCode.Stelem_I4,
        CilCode.Stelem_I8, CilCode.Stelem_R4, CilCode.Stelem_R8, CilCode.Stelem_Ref
    ];

    public static int MaxElements => CallConventionSelector.MaxArguments - 2;

    /// <summary>
    ///     Matches the start of a construction. Echo's AST shows the <c>newarr; dup</c> that csc emits as
    ///     <c>dup(newarr T (ldc n))</c>.
    /// </summary>
    public static bool TryConstruction(
        Expression<CilInstruction> expression,
        out InstructionExpression<CilInstruction>? newarr,
        out ITypeDefOrRef? elementType,
        out int length)
    {
        newarr = null;
        elementType = null;
        length = 0;

        if (!RvaFieldInit.TryArrayLiteralDup(expression, out var allocation)) return false;
        if (allocation!.Instruction.Operand is not ITypeDefOrRef named) return false;
        if (allocation.Arguments is not [InstructionExpression<CilInstruction> lengthExpression]) return false;
        if (!RvaFieldInit.TryConstantInt32(lengthExpression.Instruction, out var constant)) return false;
        if (constant < 0 || constant > MaxElements) return false;

        newarr = allocation;
        elementType = named;
        length = constant;
        return true;
    }

    public static bool TryDuplicate(Expression<CilInstruction> expression, out IVariable? source)
    {
        source = null;
        if (expression is not InstructionExpression<CilInstruction> { Instruction.OpCode.Code: CilCode.Dup } dup)
            return false;
        if (dup.Arguments is not [VariableExpression<CilInstruction> duplicated]) return false;

        source = duplicated.Variable;
        return true;
    }

    public static bool TryElementStore(
        InstructionExpression<CilInstruction> expression,
        out IVariable? array,
        out int index)
    {
        array = null;
        index = 0;

        if (!ElementStores.Contains(expression.Instruction.OpCode.Code)) return false;
        if (expression.Arguments is not
            [VariableExpression<CilInstruction> target, InstructionExpression<CilInstruction> at, _])
            return false;
        if (!RvaFieldInit.TryConstantInt32(at.Instruction, out var constant)) return false;

        array = target.Variable;
        index = constant;
        return true;
    }

    public static bool IsPassedAsNumber(ITypeDefOrRef elementType)
    {
        if ((elementType as IModuleProvider)?.ContextModule?.CorLibTypeFactory.FromType(elementType)
            is not { } corlib)
            return false;

        return corlib.ElementType is not (ElementType.Object or ElementType.String or ElementType.Void);
    }

    public static IReadOnlyDictionary<IVariable, int> CountReads(
        IEnumerable<Statement<CilInstruction>> statements)
    {
        var reads = new Dictionary<IVariable, int>();
        foreach (var statement in statements)
        foreach (var node in statement.GetAllNodes())
            if (node is VariableExpression<CilInstruction> read)
                reads[read.Variable] = reads.GetValueOrDefault(read.Variable) + 1;

        return reads;
    }
}
