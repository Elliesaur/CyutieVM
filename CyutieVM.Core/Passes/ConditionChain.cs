using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.ControlFlow;
using Echo.Ast;
using Echo.Code;

namespace CyutieVM.Core.Passes;

internal sealed class ConditionChain
{
    public ConditionChain(
        IReadOnlyList<Block> heads,
        InstructionExpression<CilInstruction> branch,
        Condition condition,
        Block taken,
        Block fallThrough,
        IReadOnlySet<IVariable> bound,
        IReadOnlyList<IReadOnlyList<Statement<CilInstruction>>> body)
    {
        Heads = heads;
        Branch = branch;
        Condition = condition;
        JumpTarget = taken;
        FallThrough = fallThrough;
        Bound = bound;
        Body = body;
    }

    /// <summary>
    ///     Gets the heads with the first one the pass reads in front and the inner ones in joining order.
    /// </summary>
    public IReadOnlyList<Block> Heads { get; }

    public InstructionExpression<CilInstruction> Branch { get; }

    public Condition Condition { get; }

    public Block JumpTarget { get; }

    public Block FallThrough { get; }

    public IReadOnlySet<IVariable> Bound { get; }

    /// <summary>Gets the statements of the inner heads without their branches in the runs they came in.</summary>
    public IReadOnlyList<IReadOnlyList<Statement<CilInstruction>>> Body { get; }

    public bool IsSingle => Heads.Count == 1;
}
