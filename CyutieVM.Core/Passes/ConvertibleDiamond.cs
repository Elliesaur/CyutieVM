using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;
using Echo.Ast;

namespace CyutieVM.Core.Passes;

/// <summary>A diamond or triangle that <see cref="IfConversion" /> can convert.</summary>
internal sealed class ConvertibleDiamond
{
    internal ConvertibleDiamond(
        ConditionChain chain,
        Block join,
        IReadOnlyList<Block> headEntries,
        IReadOnlyList<Block> arms,
        IReadOnlyList<IReadOnlyList<Statement<CilInstruction>>> armBody,
        IReadOnlyList<SsaPhi> merges,
        IReadOnlyList<SsaPhi> unread)
    {
        Chain = chain;
        Join = join;
        HeadEntries = headEntries;
        Arms = arms;
        ArmBody = armBody;
        Merges = merges;
        Unread = unread;
    }

    public ConditionChain Chain { get; }

    public Block Head => Chain.Heads[0];

    public IEnumerable<Block> InnerHeads => Chain.Heads.Skip(1);

    /// <summary>Gets the block the chain jumps to. It may be the join.</summary>
    public Block JumpTarget => Chain.JumpTarget;

    /// <summary>Gets the block the chain falls into. It may be the join.</summary>
    public Block FallThrough => Chain.FallThrough;

    /// <summary>Gets the heads that enter the join directly. A diamond has none.</summary>
    public IReadOnlyList<Block> HeadEntries { get; }

    public Block Join { get; }

    public InstructionExpression<CilInstruction> Branch => Chain.Branch;

    /// <summary>Gets the blocks between the head and the join with the fall-through one first.</summary>
    public IReadOnlyList<Block> Arms { get; }

    /// <summary>Gets the statements of the arms without their closing jumps in the runs they came in.</summary>
    public IReadOnlyList<IReadOnlyList<Statement<CilInstruction>>> ArmBody { get; }

    /// <summary>Gets the phis of <see cref="Join" /> that are read. Each becomes a select.</summary>
    public IReadOnlyList<SsaPhi> Merges { get; }

    /// <summary>Gets the phis of <see cref="Join" /> that nothing reads. They are removed with the arms.</summary>
    public IReadOnlyList<SsaPhi> Unread { get; }

    /// <summary>Gets the predecessor of the join on the path the chain jumps along.</summary>
    public Block TakenEntry => ReferenceEquals(JumpTarget, Join) ? HeadEntries[0] : JumpTarget;

    /// <summary>Gets the predecessor of the join on the path the chain falls through.</summary>
    public Block FallThroughEntry => ReferenceEquals(FallThrough, Join) ? HeadEntries[0] : FallThrough;
}
