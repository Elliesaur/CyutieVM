using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select.Instructions;

// Writes each run this build's set provides as one operation. Only here can a discovered run be written because nothing
// in the IR names it.
internal sealed partial class CodeGenerator
{
    private void FusePlanned(List<int> starts)
    {
        if (_spelling is not { } spelling || spelling.FusedRuns.Count == 0) return;

        var named = NamedIndices(starts);
        var pinned = PinnedIndices();

        var collapsed = new Instruction[_code.Count];
        var fused = new bool[_code.Count];
        var dead = new bool[_code.Count];
        var removed = 0;

        for (var at = 0; at < _code.Count; at++)
        {
            if (pinned.Contains(at)) continue;

            // FusedRuns is ordered longest first so that a run wins over its own prefix.
            foreach (var fusedRun in spelling.FusedRuns)
            {
                var length = fusedRun.Run.Count;
                if (at + length > _code.Count) continue;
                if (Blocked(named, pinned, at, length)) continue;
                if (!fusedRun.MatchesAt(_code, at)) continue;
                if (Collapsed(fusedRun, at) is not { } one) continue;

                collapsed[at] = one;
                fused[at] = true;
                for (var step = 1; step < length; step++) dead[at + step] = true;
                removed += length - 1;
                at += length - 1;

                break;
            }
        }

        if (removed == 0) return;

        var moved = new int[_code.Count + 1];
        var next = 0;
        for (var at = 0; at < _code.Count; at++)
        {
            moved[at] = next;
            if (!dead[at]) next++;
        }

        moved[_code.Count] = next;

        List<Instruction> kept = [];
        for (var at = 0; at < _code.Count; at++)
        {
            if (dead[at]) continue;

            var one = fused[at] ? collapsed[at] : _code[at];
            kept.Add(Isa.TargetOf(one) is { } address && address >= 0 && address < moved.Length
                ? Isa.Retargeted(one, moved[address])
                : one);
        }

        Relocate(moved, kept, starts);
    }

    private HashSet<int> PinnedIndices()
    {
        var pinned = new HashSet<int>(_haltJumpIndices);
        pinned.UnionWith(_alwaysTakenJumps);
        pinned.UnionWith(_cfgRaiseJumps);
        pinned.UnionWith(_propagateJumps);

        foreach (var one in _fixups)
        {
            pinned.Add(one.RaInstructionIndex);
            pinned.Add(one.JumpInstructionIndex);
        }

        foreach (var one in _methodAddresses) pinned.Add(one.InstructionIndex);
        foreach (var one in _cfgCodeAddresses) pinned.Add(one.InstructionIndex);
        foreach (var (jump, setter) in _flagReads)
        {
            pinned.Add(jump);
            if (setter >= 0) pinned.Add(setter);
        }

        foreach (var (held, from, to) in _cfgLocalDistances)
        {
            pinned.Add(held);
            pinned.Add(from);
            pinned.Add(to);
        }

        return pinned;
    }

    private static bool Blocked(HashSet<int> named, HashSet<int> pinned, int at, int length)
    {
        for (var step = 1; step < length; step++)
            if (named.Contains(at + step))
                return true;

        for (var step = 0; step < length; step++)
            if (pinned.Contains(at + step))
                return true;

        return false;
    }

    private Instruction? Collapsed(FusedRun fusedRun, int at)
    {
        if (!Plain(_code[at].Dst)) return null;

        var destination = _code[at].Dst;
        for (var step = 0; step < fusedRun.Run.Count; step++)
        {
            var one = _code[at + step];
            if (!Plain(one.Dst) || one.Dst.Register != destination.Register) return null;
            if (one.HasSrc && !Plain(one.Src) && !Literal(one.Src)) return null;
        }

        if (fusedRun.SourceAt < 0) return new Instruction(fusedRun.Idiom, destination);
        if (fusedRun.SourceAt >= fusedRun.Run.Count) return null;

        var holder = _code[at + fusedRun.SourceAt];

        return holder.HasSrc ? new Instruction(fusedRun.Idiom, destination, holder.Src) : null;
    }

    private static bool Plain(Operand operand)
    {
        return operand is { Kind: OperandKind.Register, IsIndirect: false };
    }

    private static bool Literal(Operand operand)
    {
        return operand is { Kind: OperandKind.Immediate, IsIndirect: false }
               && operand.Immediate.Tag == ValueTag.I64;
    }
}
