using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.EGraph.Extensions;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Select.Lowering;

namespace CyutieVM.Core.Select.Instructions;

internal sealed partial class CfgCodeGenerator
{
    private (Dictionary<ENode, byte> Registers, Dictionary<ENode, int> SpillSlots) AllocateBlock(
        Block block,
        BlockCode bc,
        IReadOnlyDictionary<EClassId, ENode> choices,
        List<(SsaValue Value, EClassId Class)> bodyOutputs,
        IReadOnlyList<ENode> nodes,
        ENode? sharedConditionNode)
    {
        var registers = new Dictionary<ENode, byte>();
        var spillSlots = new Dictionary<ENode, int>();
        var claimed = new HashSet<ENode>();

        void Pin(ENode node, SsaValue owner)
        {
            if (!claimed.Add(node))
                return;
            if (_allocation.Registers.TryGetValue(owner, out var reg))
                registers[node] = reg;
            else if (_allocation.SpillSlots.TryGetValue(owner, out var slot))
                spillSlots[node] = slot;
            // A dead value has no home and its node needs no slot.
        }

        foreach (var (v, c) in bc.Inputs)
            Pin(choices[bc.Graph.Find(c)], v);

        var lastUse = LastUse(nodes, choices, bc.Graph);

        var position = new Dictionary<ENode, int>();
        for (var i = 0; i < nodes.Count; i++)
            position[nodes[i]] = i;

        // An output pinned to the register of a live-in leaf before the last read would overwrite it.
        var readDuringSchedule = new Dictionary<byte, int>();
        foreach (var (_, c) in bc.Inputs)
        {
            var leaf = choices[bc.Graph.Find(c)];
            if (registers.TryGetValue(leaf, out var held) && lastUse.TryGetValue(leaf, out var until)
                                                          && (!readDuringSchedule.TryGetValue(held, out var already) ||
                                                              until > already))
                readDuringSchedule[held] = until;
        }

        // A parameter read is a move out of its arrival register at the node's position. An earlier value homed there
        // would destroy the argument.
        foreach (var node in nodes)
            if (ArrivalRegisterOf(node) is { } arrival
                && position.TryGetValue(node, out var moved)
                && (!readDuringSchedule.TryGetValue(arrival, out var read) || moved > read))
                readDuringSchedule[arrival] = moved;

        // EmitOutputHoming runs after every node and a leaf it copies out must keep its register for the whole block.
        // Only the inputs are pinned at this point.
        var readAfterSchedule = new HashSet<byte>();
        foreach (var (_, c) in bodyOutputs)
            if (registers.TryGetValue(choices[bc.Graph.Find(c)], out var incoming))
                readAfterSchedule.Add(incoming);

        // The same two readings for values in the spill band. A local shared with a handler lives there.
        var slotReadDuringSchedule = new Dictionary<int, int>();
        foreach (var (_, c) in bc.Inputs)
        {
            var leaf = choices[bc.Graph.Find(c)];
            if (spillSlots.TryGetValue(leaf, out var heldSlot) && lastUse.TryGetValue(leaf, out var slotUntil)
                && (!slotReadDuringSchedule.TryGetValue(heldSlot, out var slotAlready) || slotUntil > slotAlready))
                slotReadDuringSchedule[heldSlot] = slotUntil;
        }

        var slotReadAfterSchedule = new HashSet<int>();
        foreach (var (_, c) in bodyOutputs)
            if (spillSlots.TryGetValue(choices[bc.Graph.Find(c)], out var incomingSlot))
                slotReadAfterSchedule.Add(incomingSlot);

        foreach (var (w, c) in bodyOutputs)
        {
            // A live-out node may only be pinned to a home that aliases no operand. Clearing the home first would make
            // `dst = a / dst` divide by zero.
            var outNode = choices[bc.Graph.Find(c)];
            if (!claimed.Contains(outNode)
                && _allocation.Registers.TryGetValue(w, out var home)
                && UnsafeAliasedOperand(outNode, home, choices, bc.Graph, registers) is not null)
                continue;

            // Declines the pin when the home holds an earlier version of the variable that is copied out after the
            // schedule.
            if (!claimed.Contains(outNode)
                && _allocation.Registers.TryGetValue(w, out var aliased)
                && readAfterSchedule.Contains(aliased))
                continue;

            // Declines the pin when a live-in in that register is still read after the node. Block liveness cannot see
            // this overlap.
            if (!claimed.Contains(outNode)
                && _allocation.Registers.TryGetValue(w, out var shared)
                && readDuringSchedule.TryGetValue(shared, out var lastRead)
                && position.TryGetValue(outNode, out var definedAt)
                && lastRead > definedAt)
                continue;

            // The same applies to a slot that two versions of a local share because a handler reads it.
            if (!claimed.Contains(outNode)
                && _allocation.SpillSlots.TryGetValue(w, out var aliasedSlot)
                && slotReadAfterSchedule.Contains(aliasedSlot))
                continue;

            if (!claimed.Contains(outNode)
                && _allocation.SpillSlots.TryGetValue(w, out var sharedSlot)
                && slotReadDuringSchedule.TryGetValue(sharedSlot, out var lastSlotRead)
                && position.TryGetValue(outNode, out var definedAtSlot)
                && lastSlotRead > definedAtSlot)
                continue;

            // The node of a dead value may still be an operand here and is allocated as a temporary.
            if (!_allocation.Registers.ContainsKey(w) && !_allocation.SpillSlots.ContainsKey(w)) continue;

            Pin(outNode, w);
        }

        // What the end of the block reads stays live past the last node.
        foreach (var after in ReadAfterSchedule(bc, choices, bodyOutputs, sharedConditionNode))
            lastUse[after] = nodes.Count;

        // An argument stays in its arrival register from block entry until its move and no other value may use the
        // register before that.
        var arrivals = new Dictionary<byte, ENode>();
        foreach (var node in nodes)
        {
            if (ArrivalRegisterOf(node) is not { } arrival) continue;

            arrivals[arrival] = node;

            // The move of an unused parameter is still emitted and needs its register until then.
            if (position.TryGetValue(node, out var moves)
                && (!lastUse.TryGetValue(node, out var until) || until < moves))
                lastUse[node] = moves;
        }

        var forbidden = ForbiddenRegisters(block);
        var free = new SortedSet<int>();
        foreach (var r in _gen.Registers.Allocatable)
            if (!forbidden.Contains(r))
                free.Add(r);

        var heldBy = new Dictionary<int, ENode>();

        // Reserves each live-in register until its last use. This includes unreported parameters of the entry block.
        foreach (var (_, c) in bc.Inputs)
        {
            var inputNode = choices[bc.Graph.Find(c)];
            if (registers.TryGetValue(inputNode, out var inReg)
                && lastUse.ContainsKey(inputNode)
                && free.Remove(inReg))
                heldBy[inReg] = inputNode;
        }

        // Reserves pinned outputs for the rest of the block. A value read only by the terminator is in neither live set
        // and ForbiddenRegisters misses it.
        foreach (var (_, c) in bodyOutputs)
        {
            var outputNode = choices[bc.Graph.Find(c)];
            if (registers.TryGetValue(outputNode, out var outReg) && free.Remove(outReg))
                heldBy[outReg] = outputNode;
        }

        // A parameter pinned elsewhere still reserves its arrival register until the move that reads it. An existing
        // holder of that register is extended to the move.
        foreach (var (arrival, node) in arrivals)
        {
            if (heldBy.TryGetValue(arrival, out var holder))
            {
                if (lastUse.TryGetValue(node, out var moves)
                    && (!lastUse.TryGetValue(holder, out var until) || until < moves))
                    lastUse[holder] = moves;

                continue;
            }

            if (!free.Remove(arrival)) continue;

            heldBy[arrival] = node;
            if (claimed.Contains(node)) continue;

            claimed.Add(node);
            registers[node] = arrival;
        }

        // Only the number of temporaries without a register matters because the spill band is the binding constraint.
        var wanted = 0;

        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];

            foreach (var (reg, owner) in heldBy.ToArray())
            {
                var end = lastUse.TryGetValue(owner, out var u) ? u : -1;
                if (end < i)
                {
                    heldBy.Remove(reg);
                    free.Add(reg);
                }
            }

            if (claimed.Contains(node)) continue;
            if (!node.Op.ProducesValue()) continue;

            // The shared emission helpers assume a node's destination aliases none of its operands.
            var operandRegs = OperandRegisters(node, choices, bc.Graph, registers);
            var chosen = -1;
            foreach (var candidate in free)
                if (!operandRegs.Contains(candidate))
                {
                    chosen = candidate;
                    break;
                }

            if (chosen < 0)
            {
                wanted++;

                continue;
            }

            free.Remove(chosen);
            heldBy[chosen] = node;
            registers[node] = (byte)chosen;
        }

        if (wanted > 0)
            throw new UnsupportedIlException(null,
                $"Block IL_{block.Offset:X4} has {wanted} temporaries that no register in the free pool can hold. The "
                + $"{_convention.SpillSlotCount}-cell frame spill band already holds {_allocation.PhiCopyTempBaseSlot} "
                + $"whole-method spilled values and {_allocation.PhiCopyTempSlotCount} phi copies. The band and not "
                + "the register file limits this and the CFG backend falls back for this shape.");

        ValidateNoUnsafeAliasing(block, nodes, choices, bc.Graph, registers);
        ValidateParameterArrivals(block, bc, choices, nodes, registers, position);
        return (registers, spillSlots);
    }

    private byte? ArrivalRegisterOf(ENode node)
    {
        if (node.Op != ENodeOp.Param || node.Aux < 0) return null;

        if (_isEntryMethod)
            return node.Aux < _gen.Registers.EntryArgumentCapacity
                ? _gen.Registers.EntryArgument(node.Aux)
                : null;

        return node.Aux < _convention.Arguments.Count
               && _convention.Arguments[node.Aux] is { Kind: LocationKind.Register } placed
            ? placed.Register
            : null;
    }

    private void ValidateParameterArrivals(
        Block block,
        BlockCode bc,
        IReadOnlyDictionary<EClassId, ENode> choices,
        IReadOnlyList<ENode> nodes,
        IReadOnlyDictionary<ENode, byte> registers,
        IReadOnlyDictionary<ENode, int> position)
    {
        var storedBy = new Dictionary<ENode, SsaValue>();
        foreach (var (value, c) in bc.Inputs)
            storedBy[choices[bc.Graph.Find(c)]] = value;

        foreach (var node in nodes)
        {
            if (ArrivalRegisterOf(node) is not { } arrival) continue;
            if (!position.TryGetValue(node, out var read)) continue;

            foreach (var other in nodes)
            {
                if (other.Equals(node)) continue;
                if (!registers.TryGetValue(other, out var home) || home != arrival) continue;

                if (other.Op == ENodeOp.BlockInput && storedBy.TryGetValue(other, out var carried))
                {
                    if (carried is { IsEntry: true, Variable.IsParameter: true }
                        && GetFlatSlot(carried.Variable.Index) == node.Aux)
                        continue;

                    throw new UnsupportedIlException(null,
                        $"Block IL_{block.Offset:X4}: the live-in {carried} is homed in R{arrival} that argument "
                        + $"{node.Aux} also arrives in. Block entry cannot hold both and the CFG backend falls back "
                        + "for this shape.");
                }

                if (!position.TryGetValue(other, out var written) || written >= read) continue;

                throw new UnsupportedIlException(null,
                    $"Block IL_{block.Offset:X4}: {other.Op} is homed in R{arrival} and written before argument "
                    + $"{node.Aux} is read from that register. The CFG backend falls back for this shape.");
            }
        }
    }

    private static int? UnsafeAliasedOperand(ENode node, byte candidate,
        IReadOnlyDictionary<EClassId, ENode> choices, EGraph.EGraph graph,
        IReadOnlyDictionary<ENode, byte> registers)
    {
        if (node.Op is ENodeOp.Call or ENodeOp.CallVirt)
            return null;

        for (var k = 0; k < node.Children.Length; k++)
        {
            if (!choices.TryGetValue(graph.Find(node.Children[k]), out var producer) ||
                !registers.TryGetValue(producer, out var operandReg) ||
                operandReg != candidate)
                continue;
            if (k == 0 && PermitsChild0Alias(node.Op))
                continue;
            return k;
        }

        return null;
    }

    private static HashSet<int> OperandRegisters(ENode node, IReadOnlyDictionary<EClassId, ENode> choices,
        EGraph.EGraph graph, IReadOnlyDictionary<ENode, byte> registers)
    {
        var regs = new HashSet<int>();
        foreach (var child in node.Children)
            if (choices.TryGetValue(graph.Find(child), out var producer) && registers.TryGetValue(producer, out var r))
                regs.Add(r);
        return regs;
    }

    private static void ValidateNoUnsafeAliasing(Block block, IReadOnlyList<ENode> nodes,
        IReadOnlyDictionary<EClassId, ENode> choices, EGraph.EGraph graph, IReadOnlyDictionary<ENode, byte> registers)
    {
        foreach (var node in nodes)
        {
            if (!registers.TryGetValue(node, out var dst))
                continue;
            if (UnsafeAliasedOperand(node, dst, choices, graph, registers) is not { } aliased)
                continue;

            throw new UnsupportedIlException(null,
                $"Block IL_{block.Offset:X4}: value {node.Op} was pinned to R{dst} and aliases operand {aliased}. The "
                + "CFG backend falls back for this shape.");
        }
    }

    private static bool PermitsChild0Alias(ENodeOp op)
    {
        return op switch
        {
            ENodeOp.Add or ENodeOp.Sub or ENodeOp.Mul or ENodeOp.Div or ENodeOp.Rem
                or ENodeOp.DivUn or ENodeOp.RemUn
                or ENodeOp.AddOvf or ENodeOp.SubOvf or ENodeOp.MulOvf
                or ENodeOp.And or ENodeOp.Or or ENodeOp.Xor or ENodeOp.Not
                or ENodeOp.Shl or ENodeOp.Shr => true,
            // EmitTruncate is safe when dst equals src.
            ENodeOp.Truncate => true,
            _ => false
        };
    }

    private static Dictionary<ENode, int> LastUse(IReadOnlyList<ENode> nodes,
        IReadOnlyDictionary<EClassId, ENode> choices, EGraph.EGraph graph)
    {
        var lastUse = new Dictionary<ENode, int>();
        for (var i = 0; i < nodes.Count; i++)
        {
            foreach (var child in nodes[i].Children)
                if (choices.TryGetValue(graph.Find(child), out var producer))
                    lastUse[producer] = i;

            if (nodes[i].Op != ENodeOp.SelectOnCompare) continue;
            if (!choices.TryGetValue(graph.Find(nodes[i].Children[0]), out var condition)) continue;
            if (condition.Op != ENodeOp.Cmp) continue;

            foreach (var child in condition.Children)
                if (choices.TryGetValue(graph.Find(child), out var operand))
                    lastUse[operand] = i;
        }

        return lastUse;
    }

    private static List<ENode> ReadAfterSchedule(
        BlockCode bc,
        IReadOnlyDictionary<EClassId, ENode> choices,
        IReadOnlyList<(SsaValue Value, EClassId Class)> bodyOutputs,
        ENode? sharedConditionNode)
    {
        List<ENode> read = [];
        foreach (var (_, c) in bodyOutputs) read.Add(choices[bc.Graph.Find(c)]);
        if (bc.RaiseValue is { } raisedClass) read.Add(choices[bc.Graph.Find(raisedClass)]);
        if (bc.RaiseMaskValue is { } maskClass) read.Add(choices[bc.Graph.Find(maskClass)]);
        if (bc.ReturnValue is { } returnClass) read.Add(choices[bc.Graph.Find(returnClass)]);
        if (bc.TailTransfer is { } transferLive)
            foreach (var argument in transferLive.Arguments)
                read.Add(choices[bc.Graph.Find(argument)]);

        if (sharedConditionNode is { } conditionNode) read.Add(conditionNode);

        return read;
    }

    private IReadOnlyDictionary<ENode, IReadOnlyList<(byte Register, int Slot)>> ComputeCallPreserves(
        Block block,
        BlockCode bc,
        IReadOnlyList<ENode> nodes,
        IReadOnlyDictionary<EClassId, ENode> choices,
        IReadOnlyDictionary<ENode, byte> registers,
        IReadOnlyList<(SsaValue Value, EClassId Class)> bodyOutputs,
        ENode? sharedConditionNode)
    {
        var graph = bc.Graph;
        var result = new Dictionary<ENode, IReadOnlyList<(byte, int)>>();

        var anyInternalCall = false;
        foreach (var n in nodes)
            if (n.Op is ENodeOp.Call or ENodeOp.CallVirt)
            {
                anyInternalCall = true;
                break;
            }

        if (!anyInternalCall)
            return result;

        var forbidden = ForbiddenRegisters(block);

        // The preserve band runs from above the spill values and the phi copy band to the top. A CFG method reserves no
        // address-taken slots.
        var preserveBase = _allocation.PhiCopyTempBaseSlot + _allocation.PhiCopyTempSlotCount;

        // Records where each such value is defined to keep an earlier call from preserving an empty register. A leaf
        // keeps -1 because it holds its value from block entry.
        List<(ENode Node, int DefinedAt)> readAfter = [];
        foreach (var after in ReadAfterSchedule(bc, choices, bodyOutputs, sharedConditionNode))
        {
            var definedAt = -1;
            if (after.Op is not (ENodeOp.BlockInput or ENodeOp.Param))
                for (var n = 0; n < nodes.Count; n++)
                    if (nodes[n].Equals(after))
                    {
                        definedAt = n;
                        break;
                    }

            readAfter.Add((after, definedAt));
        }

        for (var i = 0; i < nodes.Count; i++)
        {
            var call = nodes[i];
            if (call.Op is not (ENodeOp.Call or ENodeOp.CallVirt))
                continue;

            byte? resultReg = registers.TryGetValue(call, out var rr) ? rr : null;

            // Scanning operands also catches an entry leaf that is first read after the call and is in neither live
            // set.
            var regs = new SortedSet<byte>(forbidden);
            for (var k = i + 1; k < nodes.Count; k++)
            {
                foreach (var r in OperandRegisters(nodes[k], choices, graph, registers))
                    regs.Add((byte)r);

                // A parameter read scheduled after the call needs its arrival register preserved.
                if (ArrivalRegisterOf(nodes[k]) is { } arrival) regs.Add(arrival);
            }

            // The scan above misses what only the end of the block reads. A call leaves the spill band alone.
            foreach (var (after, definedAt) in readAfter)
                if (definedAt < i && registers.TryGetValue(after, out var afterHome))
                    regs.Add(afterHome);

            foreach (var reserved in _gen.Registers.Reserved) regs.Remove(reserved);
            if (resultReg is byte res)
                regs.Remove(res);

            if (regs.Count == 0)
            {
                result[call] = [];
                continue;
            }

            if (preserveBase + regs.Count > _convention.SpillSlotCount)
                throw new UnsupportedIlException(null,
                    $"Block IL_{block.Offset:X4}: preserving {regs.Count} registers across an internal call needs "
                    + $"frame slots past the {_convention.SpillSlotCount}-cell spill band. The CFG backend falls back "
                    + "to avoid overflowing the frame.");

            var preserved = new List<(byte, int)>(regs.Count);
            var slot = preserveBase;
            foreach (var reg in regs)
                preserved.Add((reg, slot++));
            result[call] = preserved;
        }

        return result;
    }

    private IReadOnlySet<byte> ForbiddenRegisters(Block block)
    {
        // A finally is a subroutine reached from many exits with different live registers. Its temporaries may not use
        // any value home register.
        var held = _arrivalHolds.TryGetValue(block, out var arrivals) ? arrivals : [];

        if (_finallyBlocks.Contains(block))
        {
            var transparent = new HashSet<byte>(_allocation.Registers.Values);
            transparent.UnionWith(held);
            return transparent;
        }

        var forbidden = new HashSet<byte>(held);
        foreach (var v in _allocation.LiveIn(block))
            if (_allocation.Registers.TryGetValue(v, out var r))
                forbidden.Add(r);
        foreach (var v in _allocation.LiveOut(block))
            if (_allocation.Registers.TryGetValue(v, out var r))
                forbidden.Add(r);

        // The entry method reads its arguments from their arrival registers. A scratch that stages a spill in the entry
        // block must not take one.
        if (_isEntryMethod && _finallyRegions.Count > 0 && ReferenceEquals(block, _entryBlock))
            for (var i = 0;
                 i < _convention.Arguments.Count
                 && i < _gen.Registers.EntryArgumentCapacity;
                 i++)
                forbidden.Add(_gen.Registers.EntryArgument(i));

        return forbidden;
    }

    private static void ValidateEmissionOrder(Block block, IReadOnlyList<ENode> nodes,
        IReadOnlyDictionary<EClassId, ENode> choices, EGraph.EGraph graph, IReadOnlyDictionary<ENode, byte> registers)
    {
        var regHolds = new Dictionary<byte, ENode>();
        foreach (var (leaf, reg) in registers)
            if (leaf.Op == ENodeOp.BlockInput)
                regHolds[reg] = leaf;

        foreach (var node in nodes)
        {
            foreach (var child in node.Children)
            {
                if (!choices.TryGetValue(graph.Find(child), out var producer))
                    continue;
                if (!registers.TryGetValue(producer, out var r))
                    continue;
                if (regHolds.TryGetValue(r, out var holder) && !holder.Equals(producer))
                    throw new UnsupportedIlException(null,
                        $"Block IL_{block.Offset:X4}: R{r} (holding {holder.Op}) is overwritten before {node.Op} reads "
                        + "it. The CFG backend falls back to avoid a stale read.");
            }

            if (registers.TryGetValue(node, out var dst))
                regHolds[dst] = node;
        }
    }
}
