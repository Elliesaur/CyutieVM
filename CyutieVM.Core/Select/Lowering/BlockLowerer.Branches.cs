using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Values;
using Echo.Ast;

namespace CyutieVM.Core.Select.Lowering;

// A compare and branch is the one place where a comparison stays in the flags and does not become a value.
internal sealed partial class BlockLowerer
{
    internal static (int Selector, bool TakenWhenCompareHolds, bool Unsigned)? CompareBranchSelector(CilCode code)
    {
        return code switch
        {
            CilCode.Blt or CilCode.Blt_S => (CmpKind.Less, true, false),
            CilCode.Bgt or CilCode.Bgt_S => (CmpKind.Greater, true, false),
            CilCode.Beq or CilCode.Beq_S => (CmpKind.Equal, true, false),
            CilCode.Ble or CilCode.Ble_S => (CmpKind.Greater, false, false),
            CilCode.Bge or CilCode.Bge_S => (CmpKind.Less, false, false),

            // Equality needs no unsigned compare.
            CilCode.Bne_Un or CilCode.Bne_Un_S => (CmpKind.Equal, false, false),

            CilCode.Blt_Un or CilCode.Blt_Un_S => (CmpKind.Less, true, true),
            CilCode.Bgt_Un or CilCode.Bgt_Un_S => (CmpKind.Greater, true, true),
            CilCode.Ble_Un or CilCode.Ble_Un_S => (CmpKind.Greater, false, true),
            CilCode.Bge_Un or CilCode.Bge_Un_S => (CmpKind.Less, false, true),
            _ => null
        };
    }

    private void LowerCompareBranch(InstructionExpression<CilInstruction> branch, int selector,
        bool takenWhenCompareHolds, bool unsigned)
    {
        _lastInstruction = branch.Instruction;
        if (branch.Arguments.Count != 2)
            throw Unsupported(branch.Instruction, "A compare-and-branch must have exactly two operands.");
        if (branch.Instruction.Operand is not ICilLabel target)
            throw Unsupported(branch.Instruction, "A compare-and-branch with no label target is not supported.");

        _seen.Add(branch.Instruction);
        var (leftId, leftWidth) = Eval(branch.Arguments[0]);
        var (rightId, rightWidth) = Eval(branch.Arguments[1]);

        // For floats the .un suffix means unordered-true. Do not read it as unsigned.
        if (leftWidth.IsFloatingPoint() || rightWidth.IsFloatingPoint())
        {
            LowerFloatBranch(branch, target, _core.Decode(leftId), _core.Decode(rightId));
            return;
        }

        var left = _core.Decode(leftId);
        var right = _core.Decode(rightId);
        var compare = _core.EmitCompare(selector, unsigned, left, right);

        _compareBranch = new CompareBranch(compare, takenWhenCompareHolds, target, branch.Instruction);
    }

    private bool NeedsBlockLoweredCondition(InstructionExpression<CilInstruction> branch)
    {
        return branch.Arguments switch
        {
            [InstructionExpression<CilInstruction> condition] =>
                _ssa.ReachingDefinition(condition.Instruction) is null,
            [VariableExpression<CilInstruction>] => true,
            _ => false
        };
    }

    private void LowerValueBranch(InstructionExpression<CilInstruction> branch)
    {
        _lastInstruction = branch.Instruction;
        if (branch.Instruction.Operand is not ICilLabel target)
            throw Unsupported(branch.Instruction, "A conditional branch with no label target is not supported.");

        _seen.Add(branch.Instruction);
        var (conditionId, _) = Eval(branch.Arguments[0]);
        var condition = _core.Decode(conditionId);
        var compare = _core.EmitCompare(CmpKind.Equal, false, condition, _core.EmitConst(Value.I64(0)));

        _compareBranch = new CompareBranch(compare,
            branch.Instruction.OpCode.Code is CilCode.Brfalse, target, branch.Instruction);
    }

    private void LowerFloatBranch(InstructionExpression<CilInstruction> branch, ICilLabel target,
        EClassId left, EClassId right)
    {
        if (FloatComparison.Branch(branch.Instruction.OpCode.Code) is not { } comparison)
            throw Unsupported(branch.Instruction,
                $"{branch.Instruction.OpCode.Code} is not a floating point comparison this backend performs.");

        var held = _core.EmitFloatOp(comparison.Op, left, right);
        var compare = _core.EmitCompare(CmpKind.Equal, false, held, _core.EmitConst(Value.I64(0)));

        // The compare holds when the result is zero. A complementing opcode takes the target there.
        _compareBranch = new CompareBranch(compare, comparison.Negate, target,
            branch.Instruction);
    }
}
