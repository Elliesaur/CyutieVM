using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.ExceptionHandling;
using CyutieVM.Core.Front.Memory;
using Echo.Code;
using Echo.Platforms.AsmResolver;

namespace CyutieVM.Core.Front.Ssa;

/// <summary>Builds minimal SSA over a method's locals and parameters.</summary>
internal static class SsaBuilder
{
    public static SsaContext Build(EchoCfg cfg, bool handlerLocalsInMemory = false)
    {
        var blockByOffset = cfg.Blocks.ToDictionary(b => b.Offset);
        var entry = cfg.Dominators.Root;
        var architecture = new CilArchitecture(cfg.MethodBody);

        var blockStreams = new Dictionary<Block, List<(CilInstruction Ins, SsaVariable Var, VarKind Kind)>>();
        var addressTaken = new HashSet<SsaVariable>();
        var addressTakenSlots = new HashSet<object>();
        foreach (var block in cfg.Blocks)
        {
            var stream = new List<(CilInstruction, SsaVariable, VarKind)>();
            foreach (var ins in block.OrderedInstructions())
            {
                // A jmp reads every argument at once.
                if (ins.OpCode.Code == CilCode.Jmp)
                {
                    foreach (var index in ArgumentIndices(cfg))
                        stream.Add((ins, new SsaVariable(true, index), VarKind.TransferUse));
                    continue;
                }

                if (Classify(architecture, ins) is not { } classified)
                    continue;
                var (variable, kind) = classified;
                if (kind is VarKind.Address)
                {
                    addressTaken.Add(variable);
                    // Drivers key offsets by the operand instance and not by the slot number.
                    addressTakenSlots.Add(ins.Operand!);
                }

                stream.Add((ins, variable, kind));
            }

            blockStreams[block] = stream;
        }

        if (handlerLocalsInMemory)
            foreach (var (variable, slot) in HandlerShared(cfg, blockStreams))
                if (addressTaken.Add(variable))
                    addressTakenSlots.Add(slot);

        // Pass 2: def sites and the global name set (semi-pruned SSA).
        var defSites = new Dictionary<SsaVariable, HashSet<Block>>();
        var globals = new HashSet<SsaVariable>();
        var allVariables = new HashSet<SsaVariable>();
        foreach (var block in cfg.Blocks)
        {
            var definedInThisBlock = new HashSet<SsaVariable>();
            foreach (var (_, variable, kind) in blockStreams[block])
            {
                if (addressTaken.Contains(variable))
                    continue;
                allVariables.Add(variable);
                switch (kind)
                {
                    case VarKind.Use or VarKind.TransferUse when !definedInThisBlock.Contains(variable):
                        globals.Add(variable);
                        break;
                    case VarKind.Def:
                        definedInThisBlock.Add(variable);
                        (defSites.TryGetValue(variable, out var sites) ? sites : defSites[variable] = []).Add(block);
                        break;
                }
            }
        }

        // The entry defines every slot that appears with a parameter value or a zeroed local.
        foreach (var variable in allVariables)
            (defSites.TryGetValue(variable, out var sites) ? sites : defSites[variable] = []).Add(entry);

        var phisAt = new Dictionary<Block, Dictionary<SsaVariable, PhiBuilder>>();
        foreach (var variable in globals)
        {
            var worklist = new Queue<Block>(defSites[variable]);
            var everQueued = new HashSet<Block>(defSites[variable]);
            var placed = new HashSet<Block>();
            while (worklist.Count > 0)
            {
                var x = worklist.Dequeue();
                foreach (var y in cfg.Dominators.DominanceFrontier(x))
                {
                    if (!placed.Add(y))
                        continue;
                    var atY =
                        phisAt.TryGetValue(y, out var d) ? d : phisAt[y] = [];
                    atY[variable] = new PhiBuilder(variable, y);
                    if (everQueued.Add(y))
                        worklist.Enqueue(y);
                }
            }
        }

        var definitions = new List<SsaValue>();
        var stacks = new Dictionary<SsaVariable, Stack<SsaValue>>();
        var reaching = new Dictionary<CilInstruction, SsaValue>();
        var uses = new Dictionary<SsaValue, List<CilInstruction>>();
        var definedBy = new Dictionary<CilInstruction, SsaValue>(ReferenceEqualityComparer.Instance);
        var nextId = 0;

        SsaValue NewDef(SsaVariable variable, Block defBlock, SsaDefKind kind)
        {
            var value = new SsaValue(nextId++, variable, defBlock, kind);
            definitions.Add(value);
            return value;
        }

        // An entry value keeps the rename stack from being empty at a use.
        foreach (var variable in allVariables)
        {
            var stack = new Stack<SsaValue>();
            stack.Push(NewDef(variable, entry, SsaDefKind.Entry));
            stacks[variable] = stack;
        }

        Rename(cfg.Dominators.Root);

        void Rename(Block block)
        {
            var pushed = new List<SsaVariable>();

            if (phisAt.TryGetValue(block, out var blockPhis))
                foreach (var phi in blockPhis.Values.OrderBy(p => p.Variable.IsParameter).ThenBy(p => p.Variable.Index))
                {
                    phi.Result = NewDef(phi.Variable, block, SsaDefKind.Phi);
                    stacks[phi.Variable].Push(phi.Result);
                    pushed.Add(phi.Variable);
                }

            foreach (var (ins, variable, kind) in blockStreams[block])
            {
                if (addressTaken.Contains(variable))
                    continue;
                switch (kind)
                {
                    case VarKind.Use or VarKind.TransferUse:
                        var reachingValue = stacks[variable].Peek();
                        if (kind is VarKind.Use) reaching[ins] = reachingValue;
                        (uses.TryGetValue(reachingValue, out var u) ? u : uses[reachingValue] = []).Add(ins);
                        break;
                    case VarKind.Def:
                        var assigned = NewDef(variable, block, SsaDefKind.Assignment);
                        definedBy[ins] = assigned;
                        stacks[variable].Push(assigned);
                        pushed.Add(variable);
                        break;
                }
            }

            // A switch that names a target twice is one predecessor of it and gives each phi one source.
            foreach (var successor in block.Successors.Distinct())
            {
                if (!phisAt.TryGetValue(successor, out var successorPhis))
                    continue;
                foreach (var phi in successorPhis.Values)
                    phi.Sources.Add((block, stacks[phi.Variable].Peek()));
            }

            foreach (var child in cfg.Dominators.Children(block))
                Rename(child);

            for (var i = pushed.Count - 1; i >= 0; i--)
                stacks[pushed[i]].Pop();
        }

        var phis = new List<SsaPhi>();
        var phisByHeader = new Dictionary<Block, IReadOnlyList<SsaPhi>>();
        foreach (var (header, atHeader) in phisAt)
        {
            var frozen = new List<SsaPhi>(atHeader.Count);
            foreach (var phi in atHeader.Values)
            {
                var ssaPhi = new SsaPhi(phi.Variable, header, phi.Result!, phi.Sources);
                frozen.Add(ssaPhi);
                phis.Add(ssaPhi);
            }

            phisByHeader[header] = frozen;
        }

        PhiInvariants.Check(phis, addressTaken);

        var usesFrozen = uses.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<CilInstruction>)kv.Value);
        return new SsaContext(definitions, phis, reaching, usesFrozen, phisByHeader, addressTakenSlots)
        {
            DefinedBy = definedBy
        };
    }

    private static IEnumerable<(SsaVariable Variable, object Slot)> HandlerShared(
        EchoCfg cfg, Dictionary<Block, List<(CilInstruction Ins, SsaVariable Var, VarKind Kind)>> streams)
    {
        if (cfg.ExceptionHandlers.Count == 0) yield break;

        var liveness = SlotLiveness.Of(
            cfg,
            streams.ToDictionary(entry => entry.Key, entry => ReadFirst(entry.Value)),
            streams.ToDictionary(entry => entry.Key, entry => (IReadOnlySet<SsaVariable>)WrittenIn(entry.Value)));
        foreach (var region in cfg.ExceptionHandlers)
        {
            // A fault enters the handler partway through a block and keeps no write alive. Slots written in the region
            // or filter and read by the handler or later are stored in method order.
            var written = Written(
                region.ProtectedBlocks.Concat(region.Handlers.SelectMany(handler => handler.FilterBlocks ?? [])),
                streams);

            // A region entered at the method's first instruction shares with its handler each argument the handler
            // reads even if the region never writes it.
            var holdsEntry = region.ProtectedBlocks.Contains(cfg.Dominators.Root);

            foreach (var handler in region.Handlers)
            {
                foreach (var (variable, slot) in written)
                    if (liveness.Enters(handler.HandlerEntry, variable)
                        || (handler.FilterBlocks is [var filter, ..] && liveness.Enters(filter, variable)))
                        yield return (variable, slot);

                if (holdsEntry)
                    foreach (var block in handler.HandlerBlocks.Concat(handler.FilterBlocks ?? []))
                        if (streams.TryGetValue(block, out var stream))
                            foreach (var (instruction, variable, kind) in stream)
                                if (kind is VarKind.Use && instruction.Operand is Parameter argument
                                                        && InOneCell(argument))
                                    yield return (variable, argument);

                if (handler.Kind is HandlerKind.Finally or HandlerKind.Fault)
                    foreach (var shared in WrittenInHandler(handler, streams))
                        yield return shared;
            }
        }
    }

    // No edge leaves a finally or fault. A slot the handler writes and outside code reads cannot be renamed.
    private static IEnumerable<(SsaVariable Variable, object Slot)> WrittenInHandler(
        EhHandler handler, Dictionary<Block, List<(CilInstruction Ins, SsaVariable Var, VarKind Kind)>> streams)
    {
        var inside = new HashSet<Block>(handler.HandlerBlocks);
        var written = Written(inside, streams);
        if (written.Count == 0)
            yield break;

        foreach (var (block, stream) in streams)
        {
            if (inside.Contains(block)) continue;

            foreach (var (_, variable, kind) in stream)
                if (kind is VarKind.Use or VarKind.TransferUse && written.TryGetValue(variable, out var slot))
                    yield return (variable, slot);
        }
    }

    private static IReadOnlySet<SsaVariable> ReadFirst(
        IEnumerable<(CilInstruction Ins, SsaVariable Var, VarKind Kind)> stream)
    {
        HashSet<SsaVariable> read = [];
        HashSet<SsaVariable> written = [];
        foreach (var (_, variable, kind) in stream)
            if (kind is VarKind.Def)
                written.Add(variable);
            else if (!written.Contains(variable))
                read.Add(variable);

        return read;
    }

    private static HashSet<SsaVariable> WrittenIn(
        IEnumerable<(CilInstruction Ins, SsaVariable Var, VarKind Kind)> stream)
    {
        return [.. stream.Where(entry => entry.Kind is VarKind.Def).Select(entry => entry.Var)];
    }

    private static Dictionary<SsaVariable, object> Written(
        IEnumerable<Block> blocks, Dictionary<Block, List<(CilInstruction Ins, SsaVariable Var, VarKind Kind)>> streams)
    {
        Dictionary<SsaVariable, object> written = [];
        foreach (var block in blocks)
            if (streams.TryGetValue(block, out var stream))
                foreach (var (instruction, variable, kind) in stream)
                    if (kind is VarKind.Def && instruction.Operand is { } slot && InOneCell(slot))
                        written[variable] = slot;

        return written;
    }

    private static bool InOneCell(object slot)
    {
        return slot switch
        {
            CilLocalVariable local => MemoryLoweredSlots.IsSingleCellSlot(local.VariableType),
            Parameter parameter => parameter.ParameterType is not ByReferenceTypeSignature
                                                  && MemoryLoweredSlots.IsSingleCellSlot(parameter.ParameterType),
            _ => false
        };
    }

    private static (SsaVariable Variable, VarKind Kind)? Classify(CilArchitecture architecture, CilInstruction ins)
    {
        if (ins.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S or CilCode.Ldarga or CilCode.Ldarga_S)
            return (VariableFromOperand(ins), VarKind.Address);

        IList<IVariable> reads;
        IList<IVariable> writes;
        try
        {
            reads = architecture.GetReadVariables(in ins);
            writes = architecture.GetWrittenVariables(in ins);
        }
        catch (Exception ex) when (ex is not UnsupportedIlException)
        {
            // Echo's resolution throws on a malformed slot operand. It is raised here as this compiler's own exception.
            throw new UnsupportedIlException(ins,
                $"{ins.OpCode} at IL_{ins.Offset:X4} could not be classified by Echo's variable read/write analysis: "
                + $"{ex.Message}");
        }

        if (reads.Count > 0)
            return (EchoVariableMapping.ToSsaVariable(reads[0]), VarKind.Use);
        if (writes.Count > 0)
            return (EchoVariableMapping.ToSsaVariable(writes[0]), VarKind.Def);
        return null;
    }

    private static IEnumerable<int> ArgumentIndices(EchoCfg cfg)
    {
        if (cfg.MethodBody.Owner is not { } method)
            yield break;

        if (method.Signature is { HasThis: true })
            yield return -1;
        foreach (var parameter in method.Parameters)
            yield return parameter.Index;
    }

    private static SsaVariable VariableFromOperand(CilInstruction ins)
    {
        return ins.Operand switch
        {
            CilLocalVariable local => new SsaVariable(false, local.Index),
            Parameter parameter => new SsaVariable(true, parameter.Index),
            _ => throw new UnsupportedIlException(ins,
                $"{ins.OpCode} at IL_{ins.Offset:X4} is a local/parameter opcode but its operand is "
                + $"{ins.Operand?.GetType().Name ?? "null"} instead of a CilLocalVariable/Parameter.")
        };
    }

    private enum VarKind
    {
        Use,
        Def,
        Address,

        TransferUse
    }

    private sealed class PhiBuilder
    {
        public PhiBuilder(SsaVariable variable, Block header)
        {
            Variable = variable;
            Header = header;
        }

        public SsaVariable Variable { get; }
        public Block Header { get; }
        public SsaValue? Result { get; set; }
        public List<(Block Pred, SsaValue Incoming)> Sources { get; } = [];
    }
}
