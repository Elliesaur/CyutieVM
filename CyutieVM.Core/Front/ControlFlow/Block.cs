using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Passes;
using Echo.Ast;
using Echo.ControlFlow;
using Echo.Graphing;

namespace CyutieVM.Core.Front.ControlFlow;

/// <summary>One basic block of an <see cref="EchoCfg" />.</summary>
internal sealed class Block
{
    private readonly IReadOnlyDictionary<long, Block> _blocksByOffset;

    internal Block(ControlFlowNode<Statement<CilInstruction>> node, IReadOnlyDictionary<long, Block> blocksByOffset)
    {
        Node = node;
        _blocksByOffset = blocksByOffset;
        Statements = [.. node.Contents.Instructions];
        Segments = [Statements];
        Phis = [.. Statements.OfType<PhiStatement<CilInstruction>>()];
    }

    public long Offset => Node.Offset;

    public IReadOnlyList<Statement<CilInstruction>> Statements { get; private set; }

    /// <summary>Gets <see cref="Statements" /> in the runs that came from one block each in execution order.</summary>
    public IReadOnlyList<IReadOnlyList<Statement<CilInstruction>>> Segments { get; private set; }

    public IReadOnlyList<PhiStatement<CilInstruction>> Phis { get; private set; }

    public IReadOnlyList<Block> Successors => [.. Node.GetSuccessors().Select(s => _blocksByOffset[s.Offset])];

    public IReadOnlyList<Block> Predecessors => [.. Node.GetPredecessors().Select(p => _blocksByOffset[p.Offset])];

    public ControlFlowNode<Statement<CilInstruction>> Node { get; }

    /// <summary>Sets the statements of this block when an <see cref="IPass" /> moves code between blocks.</summary>
    internal void Replace(IReadOnlyList<IReadOnlyList<Statement<CilInstruction>>> segments)
    {
        Segments = segments;
        Statements = [.. segments.SelectMany(segment => segment)];
        Phis = [.. Statements.OfType<PhiStatement<CilInstruction>>()];
    }

    internal Block Of(INode node)
    {
        return _blocksByOffset[((ControlFlowNode<Statement<CilInstruction>>)node).Offset];
    }
}
