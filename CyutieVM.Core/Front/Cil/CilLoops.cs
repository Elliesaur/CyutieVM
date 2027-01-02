using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Analysis;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Finds the instructions of a body that are in a loop.</summary>
internal static class CilLoops
{
    public static IEnumerable<CilInstruction> Find(CilMethodBody body)
    {
        var code = body.Instructions;
        code.CalculateOffsets();

        var entries = Entries(body);
        var jumps = new IReadOnlyList<int>?[code.Count];
        var isStart = new bool[code.Count];
        foreach (var entry in entries) isStart[entry] = true;

        var goesBack = false;
        for (var at = 0; at < code.Count; at++)
        {
            if (CilFlow.OnlyFallsThrough(code[at])) continue;

            var targets = CilFlow.Positions(code, at);
            jumps[at] = targets;
            if (at + 1 < code.Count) isStart[at + 1] = true;

            foreach (var target in targets)
            {
                isStart[target] = true;
                goesBack |= target <= at;
            }
        }

        if (!goesBack) return [];

        var blockOf = new int[code.Count];
        var blocks = 0;
        for (var at = 0; at < code.Count; at++)
        {
            if (isStart[at]) blocks++;

            blockOf[at] = blocks - 1;
        }

        var following = new IReadOnlyList<int>[blocks];
        for (var at = 0; at < code.Count; at++)
            if (at + 1 == code.Count)
                following[blockOf[at]] = [.. (jumps[at] ?? []).Select(target => blockOf[target])];
            else if (isStart[at + 1])
                following[blockOf[at]] = [.. (jumps[at] ?? [at + 1]).Select(target => blockOf[target])];

        var isCyclic = Cycles.Find(following, entries.Select(entry => blockOf[entry]));

        return code.Where((_, at) => isCyclic[blockOf[at]]);
    }

    /// <summary>Returns the positions that the runtime starts to run a body at.</summary>
    private static List<int> Entries(CilMethodBody body)
    {
        List<int> entries = [];
        if (body.Instructions.Count > 0) entries.Add(0);

        foreach (var handler in body.ExceptionHandlers)
        foreach (var label in new[] { handler.HandlerStart, handler.FilterStart })
            if (label is not null && body.Instructions.GetIndexByOffset(label.Offset) is >= 0 and var entry)
                entries.Add(entry);

        return entries;
    }
}
