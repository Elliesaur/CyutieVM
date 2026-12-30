namespace CyutieVM.Core.Passes;

/// <summary>Says what <see cref="IfConversion" /> did with a block that ends in a conditional branch.</summary>
internal enum DiamondOutcome
{
    Converted,

    /// <summary>
    ///     The head, an arm, a joined head or the join lies in a different protected region, handler or filter than the
    ///     rest.
    /// </summary>
    RegionBoundary,

    /// <summary>
    ///     An arm stores a local that a catch, a filter or a finally reads. The frame keeps such a local in one cell.
    /// </summary>
    HandlerLocal,

    /// <summary>
    ///     The successors of the head are neither two arms that meet nor one arm and the join. Each arm must be a
    ///     single block entered only from the head.
    /// </summary>
    ArmNotSingleBlock,

    /// <summary>Both successors of the chain end in a return.</summary>
    ArmsReturn,

    /// <summary>
    ///     The join is the entry of the method or is entered by a block other than the arms and the head.
    /// </summary>
    JoinHasOtherEntries,

    /// <summary>An arm contains a statement that is not a pure integer computation.</summary>
    ArmHasEffect,

    /// <summary>An arm reads or writes a struct slot.</summary>
    StructValue,

    /// <summary>A head joined into a chain contains a statement that is not a pure integer computation.</summary>
    ConditionHasEffect,

    /// <summary>The join contains an evaluation stack merge of Echo's.</summary>
    StackMerge,

    /// <summary>
    ///     A merged value reaches the join from the head or an arm and no arm defined either incoming value.
    /// </summary>
    ArmLeavesOldValue,

    /// <summary>A value an arm bound is read outside the arms.</summary>
    ReadPastJoin,

    /// <summary>A compared operand of a joined condition is provably neither an integer nor a float.</summary>
    UnprovenCondition,

    /// <summary>No value that differs at the join is read.</summary>
    NoMerge
}
