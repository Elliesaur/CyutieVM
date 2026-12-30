using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using Echo.ControlFlow;
using Echo.Graphing.Analysis.Connectivity;
using Echo.Platforms.AsmResolver;
using Node = Echo.ControlFlow.ControlFlowNode<AsmResolver.PE.DotNet.Cil.CilInstruction>;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Gives every loop one entry by sending its other entries through a new header.</summary>
internal static class IrreducibleLoopSplitter
{
    public static void Split(CilMethodBody body)
    {
        if ((body.Owner as IModuleProvider)?.ContextModule is not { } module) return;
        if (!Bind(body)) return;

        var split = true;
        while (split)
            split = SplitOnce(body, module);
    }

    private static bool SplitOnce(CilMethodBody body, ModuleDefinition module)
    {
        body.Instructions.CalculateOffsets();

        ControlFlowGraph<CilInstruction> graph;
        try
        {
            graph = body.ConstructStaticFlowGraph();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }

        var start = graph.EntryPoint;
        return start is not null
               && FindLoop(graph, graph.Nodes.ToHashSet(), start) is { } loop
               && Rewrite(body, module, loop, start);
    }

    private static Loop? FindLoop(ControlFlowGraph<CilInstruction> graph, HashSet<Node> scope, Node start)
    {
        foreach (var members in Loops(graph, scope))
        {
            var entries = members
                .Where(node => ReferenceEquals(node, start)
                               || node.GetPredecessors().Any(other => !members.Contains(other)))
                .OrderBy(node => node.Offset)
                .ToList();

            // Nothing reaches a loop without an entry.
            if (entries.Count == 0) continue;
            if (entries.Count > 1) return new Loop(members, entries);

            var inside = members.ToHashSet();
            inside.ExceptWith(entries);
            if (FindLoop(graph, inside, start) is { } inner) return inner;
        }

        return null;
    }

    private static List<HashSet<Node>> Loops(ControlFlowGraph<CilInstruction> graph, HashSet<Node> scope)
    {
        return graph.FindStronglyConnectedComponents(node => scope.Contains((Node) node))
            .Select(part => part.Cast<Node>().ToHashSet())
            .Where(part => part.Count > 1 || part.Single().GetSuccessors().Contains(part.Single()))
            .OrderBy(part => part.Min(node => node.Offset))
            .ToList();
    }

    private static bool Rewrite(CilMethodBody body, ModuleDefinition module, Loop loop, Node start)
    {
        var instructions = body.Instructions;
        var ranges = Ranges(body);
        var heights = StackHeights.Of(body);
        var headers = loop.Entries.Select(entry => entry.Contents.Header!).ToList();
        var anchor = headers[0];
        var key = Before(ranges, instructions.IndexOf(anchor));

        for (var which = 0; which < loop.Entries.Count; which++)
        {
            var entry = loop.Entries[which];
            var at = instructions.IndexOf(headers[which]);
            if (ReferenceEquals(entry, start) || heights.At(at) is not 0 || !Enters(ranges, key, at)) return false;

            foreach (var edge in entry.GetIncomingEdges())
            {
                if (edge.Type is ControlFlowEdgeType.Abnormal) return false;
                if (edge.Type is ControlFlowEdgeType.FallThrough && !Before(ranges, at).SetEquals(key)) return false;
                if (edge.Type is not (ControlFlowEdgeType.Unconditional or ControlFlowEdgeType.Conditional)) continue;

                // A stub is in the header's exception regions. A branch can only reach it from exactly those regions
                // and a leave only from inside them.
                var footer = edge.Origin.Contents.Footer!;
                var from = Inside(ranges, instructions.IndexOf(footer));
                var leaves = footer.OpCode.Code is CilCode.Leave or CilCode.Leave_S;
                if (leaves ? !key.IsSubsetOf(from) : !from.SetEquals(key)) return false;
            }
        }

        var selector = new CilLocalVariable(module.CorLibTypeFactory.Int32);
        body.LocalVariables.Add(selector);

        var header = new CilInstruction(CilOpCodes.Ldloc, selector);

        List<CilInstruction> Stub(int which) =>
        [
            new(CilOpCodes.Ldc_I4, which),
            new(CilOpCodes.Stloc, selector),
            new(CilOpCodes.Br, new CilInstructionLabel(header))
        ];

        // Every edge into an entry goes through the header to make it part of the loop and the only way in.
        List<CilInstruction> laid = [];
        for (var which = 0; which < loop.Entries.Count; which++)
        {
            var edges = loop.Entries[which].GetIncomingEdges().ToList();

            if (edges.Any(edge => edge.Type is ControlFlowEdgeType.FallThrough))
            {
                // The stub goes right before the entry to keep the fall through.
                if (which == 0) laid.AddRange(Stub(which));
                else instructions.InsertRange(instructions.IndexOf(headers[which]), Stub(which));
            }
            else if (which == 0 && instructions.IndexOf(anchor) is > 0 and var before
                     && CilFlow.FallsThrough(instructions[before - 1]))
            {
                // The code placed before the anchor must not fall through into it.
                laid.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(anchor)));
            }

            // A branch from outside the loop and one from inside take separate stubs. A stub both reach would be a
            // second entry into the loop.
            var branched = edges
                .Where(edge => edge.Type is ControlFlowEdgeType.Unconditional or ControlFlowEdgeType.Conditional)
                .GroupBy(edge => loop.Members.Contains(edge.Origin));
            foreach (var side in branched)
            {
                var stub = Stub(which);
                laid.AddRange(stub);
                foreach (var footer in side.Select(edge => edge.Origin.Contents.Footer!).Distinct())
                    Retarget(footer, headers[which], stub[0]);
            }
        }

        laid.Add(header);
        laid.Add(new CilInstruction(CilOpCodes.Switch,
            headers.Select(target => (ICilLabel)new CilInstructionLabel(target)).ToList()));
        instructions.InsertRange(instructions.IndexOf(anchor), laid);
        instructions.CalculateOffsets();

        return true;
    }

    private static void Retarget(CilInstruction footer, CilInstruction from, CilInstruction to)
    {
        switch (footer.Operand)
        {
            case CilInstructionLabel one when ReferenceEquals(one.Instruction, from):
                footer.Operand = new CilInstructionLabel(to);
                break;
            case IList<ICilLabel> many:
                for (var i = 0; i < many.Count; i++)
                    if (many[i] is CilInstructionLabel label && ReferenceEquals(label.Instruction, from))
                        many[i] = new CilInstructionLabel(to);
                break;
        }
    }

    private static HashSet<int> Inside(List<(int Start, int End, bool IsTry)> ranges, int at)
    {
        return Enumerable.Range(0, ranges.Count).Where(r => ranges[r].Start <= at && at < ranges[r].End).ToHashSet();
    }

    private static HashSet<int> Before(List<(int Start, int End, bool IsTry)> ranges, int at)
    {
        return Enumerable.Range(0, ranges.Count).Where(r => ranges[r].Start < at && at <= ranges[r].End).ToHashSet();
    }

    private static bool Enters(List<(int Start, int End, bool IsTry)> ranges, HashSet<int> from, int at)
    {
        var inside = Inside(ranges, at);

        return from.IsSubsetOf(inside) && inside.Except(from).All(r => ranges[r].IsTry && ranges[r].Start == at);
    }

    private static List<(int Start, int End, bool IsTry)> Ranges(CilMethodBody body)
    {
        var instructions = body.Instructions;

        int At(ICilLabel? label) =>
            label is CilInstructionLabel { Instruction: { } instruction }
                ? instructions.IndexOf(instruction)
                : instructions.Count;

        List<(int Start, int End, bool IsTry)> ranges = [];
        foreach (var handler in body.ExceptionHandlers)
        {
            ranges.Add((At(handler.TryStart), At(handler.TryEnd), true));
            ranges.Add((At(handler.HandlerStart), At(handler.HandlerEnd), false));
            if (handler.FilterStart is not null)
                ranges.Add((At(handler.FilterStart), At(handler.HandlerStart), false));
        }

        return ranges;
    }

    private static bool Bind(CilMethodBody body)
    {
        var instructions = body.Instructions;
        instructions.CalculateOffsets();

        CilInstructionLabel? At(ICilLabel? label)
        {
            if (label is null) return null;

            var instruction = instructions.GetByOffset(label.Offset);

            return instruction is null ? null : new CilInstructionLabel(instruction);
        }

        foreach (var instruction in instructions)
            switch (instruction.Operand)
            {
                case CilInstructionLabel:
                    break;
                case ICilLabel one:
                    if (At(one) is not { } bound) return false;

                    instruction.Operand = bound;

                    break;
                case IList<ICilLabel> many:
                    for (var i = 0; i < many.Count; i++)
                    {
                        if (many[i] is CilInstructionLabel) continue;
                        if (At(many[i]) is not { } boundCase) return false;

                        many[i] = boundCase;
                    }

                    break;
            }

        foreach (var handler in body.ExceptionHandlers)
        {
            if (handler.TryStart is not null && At(handler.TryStart) is { } tryStart) handler.TryStart = tryStart;
            if (handler.TryEnd is not null && At(handler.TryEnd) is { } tryEnd) handler.TryEnd = tryEnd;
            if (handler.HandlerStart is not null && At(handler.HandlerStart) is { } handlerStart)
                handler.HandlerStart = handlerStart;
            if (handler.HandlerEnd is not null && At(handler.HandlerEnd) is { } handlerEnd)
                handler.HandlerEnd = handlerEnd;
            if (handler.FilterStart is not null && At(handler.FilterStart) is { } filterStart)
                handler.FilterStart = filterStart;
        }

        return true;
    }

    private sealed class Loop
    {
        public Loop(HashSet<Node> members, List<Node> entries)
        {
            Members = members;
            Entries = entries;
        }

        public HashSet<Node> Members { get; }

        public List<Node> Entries { get; }
    }
}
