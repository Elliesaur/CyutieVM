namespace CyutieVM.Core.EGraph.Extensions;

internal static class ENodeOpExtensions
{
    /// <summary>
    ///     Determines whether the last child orders the operator. That child is a region for a selection and an effect
    ///     otherwise.
    /// </summary>
    public static bool OrderedByLastChild(this ENodeOp op)
    {
        return op is ENodeOp.Cmp or ENodeOp.SelectOnCompare or ENodeOp.Region or ENodeOp.Load or ENodeOp.Store
            or ENodeOp.Call or ENodeOp.CallVirt or ENodeOp.Syscall or ENodeOp.Return
            or ENodeOp.RaiseIf or ENodeOp.NullCheck or ENodeOp.BoundsCheck or ENodeOp.CastCheck
            or ENodeOp.ExceptionObject or ENodeOp.ExceptionKey or ENodeOp.FaultingValue
            or ENodeOp.Stored;
    }

    public static bool ReachesMemory(this ENodeOp op)
    {
        return op is ENodeOp.Load or ENodeOp.Store or ENodeOp.FrameAddr or ENodeOp.Syscall
            or ENodeOp.CastCheck;
    }

    public static bool ProducesValue(this ENodeOp op)
    {
        return op switch
        {
            ENodeOp.Effect or ENodeOp.Region or ENodeOp.Cmp or ENodeOp.Store or ENodeOp.Return => false,
            _ => true
        };
    }
}
