using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Generate.Emit.Analysis;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>
///     Finds the runs of a body that a stage may write twice. Each stretch of plain code gives at most one.
/// </summary>
internal sealed class StraightRuns
{
    private const int Shortest = 6;

    private const int Longest = 40;

    private readonly HashSet<CilInstruction> _marked;
    private readonly Func<IList<CilInstruction>, StackReading, int, int, bool> _worth;

    public StraightRuns(
        HashSet<CilInstruction> marked, Func<IList<CilInstruction>, StackReading, int, int, bool> worth)
    {
        _marked = marked;
        _worth = worth;
    }

    public static List<(int From, int To)> PickRuns(List<(int From, int To)> runs, int count, Random draw)
    {
        for (var at = 0; at < count; at++)
        {
            var other = at + draw.Next(runs.Count - at);
            (runs[at], runs[other]) = (runs[other], runs[at]);
        }

        return runs.GetRange(0, count);
    }

    /// <summary>Finds the runs of a body as positions from the first instruction to the one after the last.</summary>
    public List<(int From, int To)> Find(IList<CilInstruction> code, BodyEdit edit, Random draw)
    {
        var reading = edit.Reading;
        var targets = edit.Targets();
        List<(int From, int To)> found = [];
        var start = -1;
        for (var at = 0; at <= code.Count; at++)
        {
            if (at < code.Count && Plain(code, reading, targets, at))
            {
                if (start < 0) start = at;

                continue;
            }

            if (start >= 0 && Within(code, edit, start, at, draw) is { } run) found.Add(run);

            start = -1;
        }

        return found;
    }

    private (int From, int To)? Within(IList<CilInstruction> code, BodyEdit edit, int begin, int past, Random draw)
    {
        var reading = edit.Reading;
        List<int> bounds = [];
        for (var at = begin; at <= past; at++)
            if (at < code.Count && reading.Reaches(at) && reading.DepthBefore(at) == 0)
                bounds.Add(at);

        if (bounds.Count < 2) return null;

        var first = draw.Next(bounds.Count - 1);
        for (var last = first + 1; last < bounds.Count; last++)
        {
            var length = bounds[last] - bounds[first];
            if (length < Shortest) continue;
            if (length > Longest) break;
            if (_worth(code, reading, bounds[first], bounds[last])) return (bounds[first], bounds[last]);
        }

        return null;
    }

    private bool Plain(IList<CilInstruction> code, StackReading reading, HashSet<int> targets, int at)
    {
        if (!CilFlow.IsPlain(code[at]) || (at > 0 && CilFlow.IsPrefix(code[at - 1]))) return false;

        return reading.Reaches(at) && !targets.Contains(at) && !_marked.Contains(code[at]);
    }
}
