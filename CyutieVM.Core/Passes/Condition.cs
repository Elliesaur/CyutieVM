using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Select.Lowering;
using CyutieVM.Core.Values;
using Echo.Ast;

namespace CyutieVM.Core.Passes;

/// <summary>A tree of ands and ors over the tests of a chain of conditional branches.</summary>
internal sealed class Condition
{
    private readonly InstructionExpression<CilInstruction>? _branch;
    private readonly Condition? _left;
    private readonly Condition? _right;
    private readonly bool _isAnd;
    private readonly bool _sense;
    private readonly bool _isBoolean;
    private readonly bool _isFloat;

    private Condition(InstructionExpression<CilInstruction> branch, bool sense, bool isBoolean, bool isFloat)
    {
        _branch = branch;
        _sense = sense;
        _isBoolean = isBoolean;
        _isFloat = isFloat;
    }

    private Condition(Condition left, Condition right, bool isAnd)
    {
        _left = left;
        _right = right;
        _isAnd = isAnd;
    }

    public static Condition Of(InstructionExpression<CilInstruction> branch, bool jumps, bool isBoolean, bool isFloat)
    {
        return new Condition(branch, jumps, isBoolean, isFloat);
    }

    public static Condition And(Condition left, Condition right)
    {
        return new Condition(left, right, true);
    }

    public Condition Negate()
    {
        return _branch is not null
            ? new Condition(_branch, !_sense, _isBoolean, _isFloat)
            : new Condition(_left!.Negate(), _right!.Negate(), !_isAnd);
    }

    /// <summary>Builds an expression that is one when the condition is true and zero otherwise.</summary>
    public Expression<CilInstruction> Express(ref int next)
    {
        if (_branch is null)
        {
            var left = _left!.Express(ref next);
            var right = _right!.Express(ref next);
            return Make(ref next, _isAnd ? CilOpCodes.And : CilOpCodes.Or, left, right);
        }

        var operands = _branch.Arguments.ToList();
        _branch.Arguments.Clear();
        var code = _branch.Instruction.OpCode.Code;

        if (_isFloat)
            return ExpressFloat(ref next, code, operands);

        if (BlockLowerer.CompareBranchSelector(code) is not { } compare)
        {
            var wantsZero = (code == CilCode.Brtrue) != _sense;
            if (_isBoolean) return wantsZero ? Not(ref next, operands[0]) : operands[0];

            var isZero = Make(ref next, CilOpCodes.Ceq, operands[0], Zero(ref next));
            return wantsZero ? isZero : Not(ref next, isZero);
        }

        var held = Make(ref next, CompareOpCode(compare), operands[0], operands[1]);
        return compare.TakenWhenCompareHolds == _sense ? held : Not(ref next, held);
    }

    private Expression<CilInstruction> ExpressFloat(
        ref int next, CilCode code, List<Expression<CilInstruction>> operands)
    {
        var (op, complemented) = FloatComparison.Branch(code)
                                 ?? throw new NotSupportedException($"{code} is not a floating point comparison.");
        var held = Make(ref next, FloatCompareOpCode(op), operands[0], operands[1]);

        // A complementing form jumps when the compare does not hold.
        return complemented == _sense ? Not(ref next, held) : held;
    }

    private static CilOpCode FloatCompareOpCode(FloatOp op)
    {
        return op switch
        {
            FloatOp.CompareEqual => CilOpCodes.Ceq,
            FloatOp.CompareLess => CilOpCodes.Clt,
            FloatOp.CompareGreater => CilOpCodes.Cgt,
            FloatOp.CompareLessUnordered => CilOpCodes.Clt_Un,
            FloatOp.CompareGreaterUnordered => CilOpCodes.Cgt_Un,
            _ => throw new NotSupportedException($"{op} is not a floating point comparison.")
        };
    }

    private static CilOpCode CompareOpCode((int Selector, bool TakenWhenCompareHolds, bool Unsigned) compare)
    {
        return compare.Selector switch
        {
            CmpKind.Equal => CilOpCodes.Ceq,
            CmpKind.Less => compare.Unsigned ? CilOpCodes.Clt_Un : CilOpCodes.Clt,
            _ => compare.Unsigned ? CilOpCodes.Cgt_Un : CilOpCodes.Cgt
        };
    }

    private static Expression<CilInstruction> Not(ref int next, Expression<CilInstruction> value)
    {
        return Make(ref next, CilOpCodes.Ceq, value, Zero(ref next));
    }

    private static Expression<CilInstruction> Zero(ref int next)
    {
        return new InstructionExpression<CilInstruction>(new CilInstruction(next++, CilOpCodes.Ldc_I4_0, null), []);
    }

    private static Expression<CilInstruction> Make(
        ref int next, CilOpCode code, params Expression<CilInstruction>[] operands)
    {
        return new InstructionExpression<CilInstruction>(new CilInstruction(next++, code, null), operands);
    }
}
