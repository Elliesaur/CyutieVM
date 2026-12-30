using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit.Analysis;

/// <summary>Reads which locals are written on every path to an instruction.</summary>
internal sealed class LocalAssignment
{
    private readonly ulong[]?[] _before;
    private readonly bool[] _addressed;

    public LocalAssignment(CilMethodBody body)
    {
        var flow = new BodyFlow(body);
        _before = new ulong[flow.Count][];
        _addressed = new bool[body.LocalVariables.Count];

        foreach (var instruction in body.Instructions)
            if (instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S)
                _addressed[instruction.GetLocalVariableIndex()] = true;

        if (flow.Count > 0) Solve(flow);
    }

    public bool IsAssigned(int at, int local)
    {
        if (_addressed[local] || _before[at] is not { } written) return false;

        return (written[local / 64] & (1UL << local)) != 0;
    }

    private void Solve(BodyFlow flow)
    {
        _before[0] = new ulong[flow.Words];
        Queue<int> pending = new();
        pending.Enqueue(0);
        var after = new ulong[flow.Words];
        while (pending.Count > 0)
        {
            var at = pending.Dequeue();
            _before[at]!.AsSpan().CopyTo(after);
            if (flow.Writes(at) >= 0) after[flow.Writes(at) / 64] |= 1UL << flow.Writes(at);

            foreach (var next in flow.Next(at))
            {
                if (_before[next] is not { } held)
                {
                    _before[next] = [.. after];
                    pending.Enqueue(next);

                    continue;
                }

                var changed = false;
                for (var word = 0; word < held.Length; word++)
                {
                    var met = held[word] & after[word];
                    if (met == held[word]) continue;

                    held[word] = met;
                    changed = true;
                }

                if (changed) pending.Enqueue(next);
            }
        }
    }
}
