using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Ssa;
using Echo.Ast;

namespace CyutieVM.Core.Select.Lowering;

internal sealed partial class BlockLowerer
{
    private void LowerSelect(SelectedPhi selected, InstructionExpression<CilInstruction> store)
    {
        var branch = selected.Branch.Instruction;
        _lastInstruction = store.Instruction;
        _seen.Add(store.Instruction);

        var (condition, takenWhenHolds) = ReadCondition(branch, store);
        var taken = Resolve(selected.WhenTaken);
        var fallThrough = Resolve(selected.WhenFallingThrough);

        var chosen = AstInterceptions.SelectMerge(_core, condition, takenWhenHolds, taken, fallThrough, branch);
        if (_concreteType.TryGetValue(taken, out var type)
            && _concreteType.TryGetValue(fallThrough, out var otherType)
            && type == otherType)
            _concreteType[chosen] = type;

        BindDef(store.Instruction, chosen);
    }

    private (EClassId Condition, bool TakenWhenHolds) ReadCondition(
        CilInstruction branch, InstructionExpression<CilInstruction> store)
    {
        if (CompareBranchSelector(branch.OpCode.Code) is not { } comparison)
            return (Eval(store.Arguments[0]).Id, branch.OpCode.Code == CilCode.Brtrue);

        var (leftId, leftWidth) = Eval(store.Arguments[0]);
        var (rightId, rightWidth) = Eval(store.Arguments[1]);
        var left = _core.Decode(leftId);
        var right = _core.Decode(rightId);

        if (leftWidth.IsFloatingPoint() || rightWidth.IsFloatingPoint())
        {
            if (FloatComparison.Branch(branch.OpCode.Code) is not { } floatComparison)
                throw Unsupported(branch,
                    $"{branch.OpCode.Code} is not a floating point comparison this backend performs.");

            return (_core.EmitFloatOp(floatComparison.Op, left, right), !floatComparison.Negate);
        }

        return (_core.EmitCompare(comparison.Selector, comparison.Unsigned, left, right),
            comparison.TakenWhenCompareHolds);
    }
}
