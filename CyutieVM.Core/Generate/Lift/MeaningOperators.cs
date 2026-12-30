using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Select;

namespace CyutieVM.Core.Generate.Lift;

internal static class MeaningOperators
{
    private static readonly IReadOnlyDictionary<ENodeOp, OperatorMeaning> Total = Covered();

    public static OperatorMeaning Of(ENodeOp op)
    {
        return Total.TryGetValue(op, out var meaning)
            ? meaning
            : throw new MeaningLiftRefusal($"The operator {op} is outside the set the lift maps.");
    }

    public static MeaningRelation RelationOf(BranchSense sense)
    {
        return sense switch
        {
            BranchSense.Equal => MeaningRelation.Equal,
            BranchSense.NotEqual => MeaningRelation.NotEqual,
            BranchSense.Less => MeaningRelation.Less,
            BranchSense.LessOrEqual => MeaningRelation.LessOrEqual,
            BranchSense.Greater => MeaningRelation.Greater,
            BranchSense.GreaterOrEqual => MeaningRelation.GreaterOrEqual,
            _ => throw new MeaningLiftRefusal(
                $"The sense {sense} is taken on no outcome or on every one and has no relation.")
        };
    }

    /// <summary>
    ///     Returns the effect of a call into the engine's own routines or <c>null</c> if the call goes to the host.
    /// </summary>
    public static MeaningEffect? CrossedAs(string named)
    {
        return named switch
        {
            "AwaitOnCompleted" or "AwaitUnsafeOnCompleted" => MeaningEffect.Suspend,
            "resumable" => MeaningEffect.Resume,
            "stages-regions" => MeaningEffect.Ready,
            EngineHostCalls.HostObjectQuery => MeaningEffect.Distinguish,
            _ => null
        };
    }

    private static IReadOnlyDictionary<ENodeOp, OperatorMeaning> Covered()
    {
        Dictionary<ENodeOp, OperatorMeaning> covered = [];
        foreach (var op in Enum.GetValues<ENodeOp>())
            covered[op] = Meant(op);

        return covered;
    }

    private static OperatorMeaning Meant(ENodeOp op)
    {
        return op switch
        {
            ENodeOp.Add => OperatorMeaning.Directly(MeaningEffect.Add),
            ENodeOp.Sub => OperatorMeaning.Directly(MeaningEffect.Subtract),
            ENodeOp.Mul => OperatorMeaning.Directly(MeaningEffect.Multiply),
            ENodeOp.And => OperatorMeaning.Directly(MeaningEffect.And),
            ENodeOp.Or => OperatorMeaning.Directly(MeaningEffect.Or),
            ENodeOp.Xor => OperatorMeaning.Directly(MeaningEffect.Xor),
            ENodeOp.Not => OperatorMeaning.Directly(MeaningEffect.Complement),
            ENodeOp.Shl => OperatorMeaning.Directly(MeaningEffect.ShiftLeft),

            // The graph's right shift is always logical and its comparison always signed. An arithmetic shift is built
            // from the logical one and an unsigned order from a borrow.
            ENodeOp.Shr => OperatorMeaning.Directly(MeaningEffect.ShiftRight),
            ENodeOp.Cmp => OperatorMeaning.Directly(MeaningEffect.Compare, readsSigned: true),
            ENodeOp.Load => OperatorMeaning.Directly(MeaningEffect.Read),
            ENodeOp.Store => OperatorMeaning.Directly(MeaningEffect.Write),
            ENodeOp.Select => OperatorMeaning.Directly(MeaningEffect.Select),
            ENodeOp.Return => OperatorMeaning.Directly(MeaningEffect.Return),
            ENodeOp.Truncate => OperatorMeaning.Directly(MeaningEffect.Convert),

            ENodeOp.SelectOnCompare => OperatorMeaning.Directly(MeaningEffect.Select),

            // ExceptionKey is refused because a receiver here binds the fault object itself.
            ENodeOp.ExceptionObject => OperatorMeaning.Directly(MeaningEffect.Accept),
            ENodeOp.ExceptionKey => OperatorMeaning.Shaped(OperatorShape.Refused),

            ENodeOp.Div => OperatorMeaning.Dividing(MeaningEffect.Divide, readsSigned: true),
            ENodeOp.DivUn => OperatorMeaning.Dividing(MeaningEffect.Divide, readsSigned: false),
            ENodeOp.Rem => OperatorMeaning.Dividing(MeaningEffect.Remainder, readsSigned: true),
            ENodeOp.RemUn => OperatorMeaning.Dividing(MeaningEffect.Remainder, readsSigned: false),

            // Checked operators here are signed. The unsigned ones are lowered to a computation and a conditional raise
            // before the graph is built.
            ENodeOp.AddOvf => OperatorMeaning.Overflowing(MeaningEffect.Add),
            ENodeOp.SubOvf => OperatorMeaning.Overflowing(MeaningEffect.Subtract),
            ENodeOp.MulOvf => OperatorMeaning.Overflowing(MeaningEffect.Multiply),

            ENodeOp.Call => OperatorMeaning.Faulting(MeaningEffect.Invoke),
            ENodeOp.CallVirt => OperatorMeaning.Faulting(MeaningEffect.Invoke),
            ENodeOp.Syscall => OperatorMeaning.Faulting(MeaningEffect.Cross),

            ENodeOp.NullCheck => OperatorMeaning.Guarding(MeaningEffect.Compare),
            ENodeOp.BoundsCheck => OperatorMeaning.Guarding(MeaningEffect.Compare),
            ENodeOp.CastCheck => OperatorMeaning.Guarding(MeaningEffect.Distinguish),

            ENodeOp.RaiseIf => OperatorMeaning.Raising(),

            ENodeOp.Const => OperatorMeaning.Shaped(OperatorShape.Constant),
            ENodeOp.Param => OperatorMeaning.Shaped(OperatorShape.Parameter),
            ENodeOp.BlockInput => OperatorMeaning.Shaped(OperatorShape.Arrives),
            ENodeOp.Region => OperatorMeaning.Shaped(OperatorShape.Orders),
            ENodeOp.Effect => OperatorMeaning.Shaped(OperatorShape.Orders),
            ENodeOp.FaultingValue => OperatorMeaning.Shaped(OperatorShape.Aliases),
            ENodeOp.MethodAddr => OperatorMeaning.Shaped(OperatorShape.Names),
            ENodeOp.FrameAddr => OperatorMeaning.Shaped(OperatorShape.Addresses),

            ENodeOp.Stored => OperatorMeaning.Shaped(OperatorShape.Refused),
            _ => throw new MeaningLiftRefusal(
                $"The operator {op} has no row in the map and its meaning is not defined.")
        };
    }
}
