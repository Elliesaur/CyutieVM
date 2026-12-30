using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Select.Instructions.Routines;
using CyutieVM.Core.Vm;
using EClassId = CyutieVM.Core.EGraph.EClassId;
using ENode = CyutieVM.Core.EGraph.ENode;

namespace CyutieVM.Core.Select.Instructions;

// Contains the scratch pool of one node and the moves and loads whose safety depends on it.
internal sealed partial class CodeGenerator
{
    /// <summary>Loads <c>[baseReg+offset]</c> into <paramref name="dst" /> whatever it already contains.</summary>
    internal void LoadSafe(byte dst, byte baseReg, int offset)
    {
        if (dst == baseReg)
        {
            // Clearing dst first would destroy the address.
            var tmp = Scratch();
            Add(tmp, Operand.Mem(baseReg, offset));
            SafeMoveReg(dst, tmp);
            return;
        }

        AndInto(dst, _layout.Zero);
        _code.Add(Isa.Add(Operand.Reg(dst), Operand.Mem(baseReg, offset)));
    }

    private void MovSafe(byte dst, Operand src)
    {
        // A move of a register to itself emits nothing. The clear and add form would destroy the source.
        if (src.Kind == OperandKind.Register && src.Register == dst)
            return;
        if (_own is not null)
        {
            if (Isa.Move(_spelling, Operand.Reg(dst), src) is { } overwrite)
            {
                _code.Add(overwrite);

                return;
            }

            AndInto(dst, _layout.Zero);
        }

        Add(dst, src);
    }

    private void BeginNode(ENode node)
    {
        _liveReg.Clear();
        _nodeReserved.Clear();
        if (_spillSlots.Count == 0) return;

        foreach (var child in Operands(node))
            if (_choices.TryGetValue(child, out var producer)
                && _spillSlots.TryGetValue(producer, out var inSlot)
                && !_liveReg.ContainsKey(producer))
            {
                var r = ReserveScratch();
                LoadSafe(r, _layout.FramePointer, SlotOffset(inSlot));
                _liveReg[producer] = r;
            }

        // A BlockInput leaf is already in its home. Staging a spilled one would write zero over the live value.
        if (node.Op != ENodeOp.BlockInput && _spillSlots.ContainsKey(node))
            _liveReg[node] = ReserveScratch();
    }

    private IEnumerable<EClassId> Operands(ENode node)
    {
        foreach (var child in node.Children) yield return child;

        if (node.Op != ENodeOp.SelectOnCompare) yield break;
        if (!_choices.TryGetValue(node.Children[0], out var condition)) yield break;
        if (condition.Op != ENodeOp.Cmp) yield break;

        foreach (var child in condition.Children) yield return child;
    }

    private void EndNode(ENode node)
    {
        if (node.Op != ENodeOp.BlockInput && _spillSlots.TryGetValue(node, out var outSlot))
            EmitStore(_layout.FramePointer, SlotOffset(outSlot), _liveReg[node]);

        foreach (var r in _nodeReserved)
        {
            _baseUsed.Remove(r);
            _usedRegisters.Remove(r);
        }

        _nodeReserved.Clear();
        _liveReg.Clear();
    }

    private byte ScratchRun(int count)
    {
        if (_own is null)
        {
            // The packed scheme of a lone method must not let the run straddle the reserved gap.
            var packedBase = _layout.NextAllocatableRunStart(_nextScratchPacked, count);
            _nextScratchPacked = packedBase + count;
            _scratchChosen += count;
            if (packedBase + count - 1 > _layout.MaxRegister)
                throw new UnsupportedIlException(null,
                    "Out of scratch registers for syscall args; method exceeds reserved scratch headroom.");
            return (byte)packedBase;
        }

        for (byte b = 1; b + count - 1 <= _layout.MaxRegister; b++)
        {
            var free = true;
            for (var r = b; r < b + count; r++)
                if (_usedRegisters.Contains(r))
                {
                    free = false;
                    break;
                }

            if (!free) continue;

            for (var r = b; r < b + count; r++)
            {
                _usedRegisters.Add(r);
                AndInto(r, _layout.Zero);
            }

            _scratchChosen += count;

            return b;
        }

        throw new UnsupportedIlException(null,
            "Out of contiguous scratch registers for syscall args; method exceeds reserved scratch headroom.");
    }

    internal byte Scratch()
    {
        if (_own is null)
        {
            _nextScratchPacked = _layout.NextAllocatable(_nextScratchPacked);
            if (_nextScratchPacked > _layout.MaxRegister)
                throw new UnsupportedIlException(null,
                    "Out of scratch registers; method exceeds reserved scratch headroom.");
            _scratchChosen++;
            return (byte)_nextScratchPacked++;
        }

        while (_nextScratchCandidate <= _layout.MaxRegister && _usedRegisters.Contains(_nextScratchCandidate))
            _nextScratchCandidate++;
        if (_nextScratchCandidate > _layout.MaxRegister)
            throw new UnsupportedIlException(null,
                "Out of scratch registers; method exceeds reserved scratch headroom.");
        var chosen = _nextScratchCandidate++;
        _usedRegisters.Add(chosen);
        AndInto(chosen, _layout.Zero);
        _scratchChosen++;
        return chosen;
    }

    private int ScratchHeadroom()
    {
        var free = 0;
        if (_own is null)
        {
            for (var next = _layout.NextAllocatable(_nextScratchPacked);
                 next <= _layout.MaxRegister;
                 next = _layout.NextAllocatable(next + 1))
                free++;

            return free;
        }

        for (var probe = _nextScratchCandidate; probe <= _layout.MaxRegister; probe++)
            if (!_usedRegisters.Contains(probe))
                free++;

        return free;
    }

    private void CheckScratchUse<TWrite>(EmissionRoutine<TWrite> routine, Action write)
        where TWrite : Delegate
    {
        var before = _scratchChosen;
        write();
        var took = _scratchChosen - before;

        if (took > routine.Scratch)
            throw new NotSupportedException(
                $"The routine '{routine.Name}' declares {routine.Scratch} scratch registers and used {took}.");
    }

    private IReadOnlyList<(int Jump, int Setter)> StaleFlagReads()
    {
        List<(int Jump, int Setter)> stale = [];
        foreach (var (jump, setter) in _flagReads)
        {
            var adjacent = setter >= 0 && setter < jump;
            for (var i = setter + 1; adjacent && i < jump; i++)
                adjacent = Isa.SenseOf(_code[i]) is not null;
            if (!adjacent)
                stale.Add((jump, setter));
        }

        return stale;
    }
}
