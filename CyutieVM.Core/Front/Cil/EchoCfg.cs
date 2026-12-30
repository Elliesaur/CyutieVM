using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.ExceptionHandling;
using Echo.Ast;
using Echo.Ast.Construction;
using Echo.ControlFlow;
using Echo.ControlFlow.Regions;
using Echo.Platforms.AsmResolver;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Adapts Echo's CFG and AST phi placement of one method for the SSA front end.</summary>
internal sealed class EchoCfg
{
    private readonly List<Block> _blocks;
    private readonly List<EhRegion> _exceptionHandlers;
    private readonly IReadOnlyDictionary<Block, EhRegion> _protecting;
    private IInstructionFacts? _instructionFacts;

    private EchoCfg(
        CilMethodBody methodBody,
        List<Block> blocks,
        BlockDominators dominators,
        IReadOnlyList<(Block From, Block To)> backEdges,
        List<EhRegion> exceptionHandlers,
        IReadOnlyDictionary<Block, EhRegion> protecting)
    {
        MethodBody = methodBody;
        _blocks = blocks;
        Dominators = dominators;
        BackEdges = backEdges;
        _exceptionHandlers = exceptionHandlers;
        _protecting = protecting;
    }

    public CilMethodBody MethodBody { get; }

    public IInstructionFacts InstructionFacts => _instructionFacts ??= new CilInstructionFacts(MethodBody);

    public IReadOnlyList<Block> Blocks => _blocks;

    public BlockDominators Dominators { get; }

    /// <summary>Gets the loop back-edges: every CFG edge whose target dominates its source.</summary>
    public IReadOnlyList<(Block From, Block To)> BackEdges { get; }

    public IReadOnlyList<EhRegion> ExceptionHandlers => _exceptionHandlers;

    /// <summary>Gets the edges a fault takes from a protected block to a handler by way of any filters.</summary>
    public IReadOnlyList<(Block From, Block To)> HandlerEdges => ComputeHandlerEdges(_exceptionHandlers);

    /// <summary>
    ///     Gets the innermost region whose protected body contains <paramref name="block" />. Returns <c>null</c> if
    ///     none does.
    /// </summary>
    public EhRegion? Protecting(Block block)
    {
        return _protecting.TryGetValue(block, out var region) ? region : null;
    }

    public static EchoCfg Build(MethodDefinition method)
    {
        var body = method.CilMethodBody
                   ?? throw new UnsupportedIlException(null, $"{method} has no CIL method body to build a CFG from.");

        body.Instructions.ExpandMacros();

        // A loop with a second entry is refused below. Splitting it first lets the generated async shape through.
        IrreducibleLoopSplitter.Split(body);

        // A switch over a computed value is given a local to read from. Async iterator resumption produces such a
        // switch and the terminator cannot otherwise refer to its value.
        if ((method as IModuleProvider)?.ContextModule is { } owning)
            SwitchIndexNormalization.Apply(body, owning);

        ControlFlowGraph<CilInstruction> raw;
        try
        {
            raw = body.ConstructStaticFlowGraph();
        }
        catch (Exception ex) when (ex is not UnsupportedIlException)
        {
            throw new UnsupportedIlException(null,
                $"Echo could not build a static flow graph for {method}: {ex.Message}");
        }

        ControlFlowGraph<Statement<CilInstruction>> lifted;
        try
        {
            lifted = raw.Lift(new SafeToMove());
        }
        catch (Exception ex) when (ex is not UnsupportedIlException)
        {
            throw new UnsupportedIlException(null, $"Echo could not lift {method} to its AST-typed CFG: {ex.Message}");
        }

        var blocksByOffset = new Dictionary<long, Block>();
        var blocks = new List<Block>(lifted.Nodes.Count);
        foreach (var node in lifted.Nodes)
        {
            var block = new Block(node, blocksByOffset);
            blocksByOffset[node.Offset] = block;
            blocks.Add(block);
        }

        if (lifted.EntryPoint is not { } entryNode)
            throw new UnsupportedIlException(null, $"Echo's lifted CFG for {method} has no entry point.");
        var entry = blocksByOffset[entryNode.Offset];

        var rawEhRegions = new List<ExceptionHandlerRegion<Statement<CilInstruction>>>();
        CollectExceptionHandlerRegions(lifted.Regions, rawEhRegions);
        Dictionary<ExceptionHandlerRegion<Statement<CilInstruction>>, EhRegion> regionsByEcho =
            new(ReferenceEqualityComparer.Instance);
        List<EhRegion> exceptionHandlers = [];
        foreach (var echoRegion in rawEhRegions)
        {
            var parent = FindHandlerRegion(echoRegion) is { } above ? regionsByEcho[above] : null;
            var made = BuildEhRegion(echoRegion, parent, blocksByOffset, body.ExceptionHandlers);
            regionsByEcho[echoRegion] = made;
            exceptionHandlers.Add(made);
        }

        Dictionary<Block, EhRegion> protecting = new(ReferenceEqualityComparer.Instance);
        foreach (var block in blocks)
            if (FindHandlerRegion(block.Node.ParentRegion) is { } holder)
                protecting[block] = regionsByEcho[holder];

        var handlerEdges = ComputeHandlerEdges(exceptionHandlers);
        var dominators = BlockDominators.Build(blocks, entry, handlerEdges);

        RejectIrreducibleControlFlow(blocks, entry, dominators, method);

        var backEdges = new List<(Block From, Block To)>();
        foreach (var from in blocks)
        foreach (var to in from.Successors)
            if (dominators.Dominates(to, from))
                backEdges.Add((from, to));

        return new EchoCfg(body, blocks, dominators, backEdges, exceptionHandlers, protecting);
    }

    // A filter gets an edge to its own handler and to each later clause because it may reject the fault.
    private static List<(Block From, Block To)> ComputeHandlerEdges(IReadOnlyList<EhRegion> regions)
    {
        var edges = new List<(Block From, Block To)>();
        foreach (var region in regions)
        {
            List<Block> refusing = [];
            foreach (var handler in region.Handlers)
            {
                IReadOnlyList<Block> filter = handler.FilterBlocks ?? [];
                var entered = filter.Count > 0 ? filter[0] : handler.HandlerEntry;

                edges.AddRange(region.ProtectedBlocks.Concat(refusing).Select(block => (block, entered)));
                edges.AddRange(filter.Select(block => (block, handler.HandlerEntry)));
                refusing.AddRange(filter);
            }
        }

        return edges;
    }

    /// <summary>
    ///     Removes the edge from <paramref name="from" /> to <paramref name="to" /> and the blocks that become
    ///     unreachable.
    /// </summary>
    public bool RemoveEdge(Block from, Block to)
    {
        var edge = from.Node.GetOutgoingEdges()
            .FirstOrDefault(e => ReferenceEquals(e.Target, to.Node));
        if (edge is null)
            return false;

        switch (edge.Type)
        {
            case ControlFlowEdgeType.FallThrough or ControlFlowEdgeType.Unconditional:
                from.Node.UnconditionalEdge = null;
                break;
            case ControlFlowEdgeType.Conditional:
                from.Node.ConditionalEdges.Remove(edge);
                break;
            default:
                return false;
        }

        PruneUnreachable();
        return true;
    }

    /// <summary>
    ///     Replaces a branch with its <paramref name="arms" /> and any chained head by one edge from
    ///     <paramref name="head" /> to <paramref name="join" />.
    /// </summary>
    public void CollapseBranch(Block head, IReadOnlyList<Block> arms, Block join)
    {
        foreach (var arm in arms)
        {
            arm.Node.UnconditionalEdge = null;
            foreach (var edge in arm.Node.ConditionalEdges.ToList())
                arm.Node.ConditionalEdges.Remove(edge);

            Drop(arm);
        }

        foreach (var edge in head.Node.ConditionalEdges.ToList())
            head.Node.ConditionalEdges.Remove(edge);

        head.Node.UnconditionalEdge = null;
        head.Node.ConnectWith(join.Node, ControlFlowEdgeType.Unconditional);
        PruneUnreachable();
    }

    /// <summary>
    ///     Joins <paramref name="next" /> onto <paramref name="head" /> and drops <paramref name="next" />.
    /// </summary>
    public void MergeBlocks(Block head, Block next)
    {
        head.Node.UnconditionalEdge = null;
        foreach (var edge in next.Node.ConditionalEdges.ToList())
        {
            next.Node.ConditionalEdges.Remove(edge);
            head.Node.ConnectWith(edge.Target, ControlFlowEdgeType.Conditional);
        }

        if (next.Node.UnconditionalEdge is { } onward)
        {
            var target = onward.Target;
            var type = onward.Type;
            next.Node.UnconditionalEdge = null;
            head.Node.ConnectWith(target, type);
        }

        Drop(next);
    }

    private void Drop(Block block)
    {
        _blocks.Remove(block);
        foreach (var region in ExceptionHandlers)
            region.Drop(block);
    }

    /// <summary>Drops unreachable blocks and the regions whose protected body is unreachable.</summary>
    public bool PruneUnreachable()
    {
        // A handler or filter is a root once any block it guards is reached. This repeats because a handler can guard
        // blocks of its own.
        var reachable = BlockReachability.Forward([Dominators.Root]);
        HashSet<EhRegion> entered = new(ReferenceEqualityComparer.Instance);
        while (_exceptionHandlers.FirstOrDefault(
                   region => !entered.Contains(region) && region.ProtectedBlocks.Any(reachable.Contains)) is { } region)
        {
            entered.Add(region);
            reachable.UnionWith(BlockReachability.Forward(BlockReachability.AbnormalRoots(region)));
        }

        var before = _blocks.Count;
        _blocks.RemoveAll(b => !reachable.Contains(b));
        var dead = _exceptionHandlers.RemoveAll(region => !entered.Contains(region));

        return _blocks.Count != before || dead > 0;
    }

    private static void RejectIrreducibleControlFlow(
        IReadOnlyList<Block> blocks,
        Block entry,
        BlockDominators dominators,
        MethodDefinition method)
    {
        var visited = new HashSet<Block>();
        var onStack = new HashSet<Block>();
        var frames = new Stack<(Block Node, IEnumerator<Block> Successors)>();
        List<string> entries = [];

        Push(entry);

        while (frames.Count > 0)
        {
            var (node, successors) = frames.Peek();

            if (!successors.MoveNext())
            {
                onStack.Remove(node);
                frames.Pop();
                continue;
            }

            var successor = successors.Current;
            if (onStack.Contains(successor))
            {
                if (!dominators.Dominates(successor, node))
                    entries.Add($"IL_{node.Offset:X4} -> IL_{successor.Offset:X4}");
            }
            else if (visited.Add(successor))
            {
                Push(successor);
            }
        }

        if (entries.Count > 0)
            throw new UnsupportedIlException(null,
                $"{method} has an irreducible loop over {blocks.Count} blocks: {entries.Count} retreating "
                + (entries.Count == 1 ? "edge does not dominate its source " : "edges do not dominate their sources ")
                + $"({string.Join(", ", entries)}).");

        return;

        void Push(Block node)
        {
            visited.Add(node);
            onStack.Add(node);
            frames.Push((node, node.Successors.GetEnumerator()));
        }
    }

    private static ExceptionHandlerRegion<Statement<CilInstruction>>? FindHandlerRegion(
        IControlFlowRegion<Statement<CilInstruction>>? start)
    {
        var child = start;
        var parent = child?.ParentRegion;
        while (child is not null && parent is not null)
        {
            if (parent is ExceptionHandlerRegion<Statement<CilInstruction>> holder
                && ReferenceEquals(holder.ProtectedRegion, child))
                return holder;

            child = parent;
            parent = parent.ParentRegion;
        }

        return null;
    }

    private static void CollectExceptionHandlerRegions(
        IEnumerable<ControlFlowRegion<Statement<CilInstruction>>> regions,
        List<ExceptionHandlerRegion<Statement<CilInstruction>>> found)
    {
        foreach (var region in regions)
        {
            if (region is ExceptionHandlerRegion<Statement<CilInstruction>> handlerRegion)
                found.Add(handlerRegion);
            CollectExceptionHandlerRegions(region.GetSubRegions(), found);
        }
    }

    private static EhRegion BuildEhRegion(
        ExceptionHandlerRegion<Statement<CilInstruction>> region,
        EhRegion? parent,
        IReadOnlyDictionary<long, Block> blocksByOffset,
        IList<CilExceptionHandler> clauses)
    {
        List<Block> protectedBlocks =
            [.. region.ProtectedRegion.GetNodes().Select(n => blocksByOffset[n.Offset]).OrderBy(b => b.Offset)];

        // Echo orders handlers by start offset. A fault is offered to them in exception table order.
        List<EhHandler> handlers =
        [
            .. region.Handlers
                .OrderBy(h => h.Tag is CilExceptionHandler clause ? clauses.IndexOf(clause) : -1)
                .Select(h => BuildEhHandler(h, blocksByOffset))
        ];

        return new EhRegion { Parent = parent, ProtectedBlocks = protectedBlocks, Handlers = handlers };
    }

    private static EhHandler BuildEhHandler(
        HandlerRegion<Statement<CilInstruction>> handler,
        IReadOnlyDictionary<long, Block> blocksByOffset)
    {
        if (handler.Tag is not CilExceptionHandler clause)
            throw new UnsupportedIlException(null,
                "Echo's exception handler region has no originating CilExceptionHandler tag.");

        var kind = clause.HandlerType switch
        {
            CilExceptionHandlerType.Exception => HandlerKind.Catch,
            CilExceptionHandlerType.Filter => HandlerKind.Filter,
            CilExceptionHandlerType.Finally => HandlerKind.Finally,
            CilExceptionHandlerType.Fault => HandlerKind.Fault,
            var other => throw new UnsupportedIlException(null, $"Unknown CIL exception handler type {other}.")
        };

        var entryNode = handler.Contents.GetEntryPoint()
                        ?? throw new UnsupportedIlException(null,
                            "Echo's exception handler region has no entry point.");

        List<Block> handlerBlocks =
            [.. handler.Contents.GetNodes().Select(n => blocksByOffset[n.Offset]).OrderBy(b => b.Offset)];
        List<Block>? filterBlocks = handler.Prologue is null
            ? null
            : [.. handler.Prologue.GetNodes().Select(n => blocksByOffset[n.Offset]).OrderBy(b => b.Offset)];

        return new EhHandler
        {
            Kind = kind,
            CatchType = kind == HandlerKind.Catch ? clause.ExceptionType : null,
            HandlerEntry = blocksByOffset[entryNode.Offset],
            HandlerBlocks = handlerBlocks,
            FilterBlocks = filterBlocks
        };
    }
}
