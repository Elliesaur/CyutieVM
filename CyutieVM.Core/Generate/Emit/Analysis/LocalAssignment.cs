using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit.Analysis;

/// <summary>Reads which locals are written on every path to an instruction.</summary>
internal sealed class LocalAssignment
{
    private readonly BodyFlow _flow;
    private readonly bool[] _addressed;
    private readonly int[] _startOf;
    private readonly Dictionary<int, ulong[]> _before = [];
    private readonly ulong[] _written;
    private int _writtenAt = -1;

    public LocalAssignment(CilMethodBody body)
    {
        _flow = new BodyFlow(body);
        _addressed = new bool[body.LocalVariables.Count];
        _startOf = new int[_flow.Count];
        _written = new ulong[_flow.Words];

        foreach (var instruction in body.Instructions)
            if (instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S)
                _addressed[instruction.GetLocalVariableIndex()] = true;

        if (_flow.Count == 0) return;

        Cut();
        Solve();
    }

    public bool IsAssigned(int at, int local)
    {
        if (_addressed[local] || !_before.TryGetValue(_startOf[at], out var before)) return false;
        if (Contains(before, local)) return true;

        // Most questions are about one position or a later one of the same block.
        if (_writtenAt < 0 || _writtenAt > at || _startOf[_writtenAt] != _startOf[at])
        {
            before.AsSpan().CopyTo(_written);
            _writtenAt = _startOf[at];
        }

        for (; _writtenAt < at; _writtenAt++) Write(_writtenAt, _written);

        return Contains(_written, local);
    }

    // Nothing enters or leaves a block but at its ends. Inside it the written locals only become more.
    private void Cut()
    {
        var entries = new int[_flow.Count];
        for (var at = 0; at < _flow.Count; at++)
            foreach (var next in _flow.Next(at))
                entries[next]++;

        for (var at = 1; at < _flow.Count; at++)
            _startOf[at] = entries[at] == 1 && _flow.Next(at - 1) is [var only] && only == at ? _startOf[at - 1] : at;
    }

    private void Solve()
    {
        _before[0] = new ulong[_flow.Words];
        Queue<int> pending = new([0]);
        var after = new ulong[_flow.Words];
        while (pending.Count > 0)
        {
            var start = pending.Dequeue();
            _before[start].AsSpan().CopyTo(after);
            var end = start;
            for (; end + 1 < _flow.Count && _startOf[end + 1] == start; end++) Write(end, after);

            Write(end, after);
            foreach (var next in _flow.Next(end))
                if (Meet(next, after))
                    pending.Enqueue(next);
        }
    }

    /// <summary>Returns whether fewer locals are known to be written before a block than until now.</summary>
    private bool Meet(int start, ulong[] written)
    {
        if (!_before.TryGetValue(start, out var held))
        {
            _before[start] = [.. written];

            return true;
        }

        var changed = false;
        for (var word = 0; word < held.Length; word++)
        {
            var met = held[word] & written[word];
            changed |= met != held[word];
            held[word] = met;
        }

        return changed;
    }

    private void Write(int at, ulong[] written)
    {
        var local = _flow.Writes(at);
        if (local >= 0) written[local / 64] |= 1UL << local;
    }

    private static bool Contains(ulong[] written, int local)
    {
        return (written[local / 64] & (1UL << local)) != 0;
    }
}
