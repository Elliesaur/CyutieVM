using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit.Faces;

/// <summary>
///     Orders the statements of two blocks so that as many as possible meet one of their own shape or
///     another operation on two words. A statement stays
///     behind every other one whose result or effect it may depend on.
/// </summary>
internal sealed class FacedSchedule
{
    private readonly IReadOnlyList<FacedStatement> _statements;
    private readonly List<int>[] _after;
    private readonly int[] _waits;
    private readonly int[] _reach;
    private readonly Dictionary<string, SortedSet<(int Reach, int At)>> _ready = new(StringComparer.Ordinal);
    private int _left;

    private FacedSchedule(IReadOnlyList<FacedStatement> statements)
    {
        _statements = statements;
        _after = [.. statements.Select(_ => new List<int>())];
        _waits = new int[statements.Count];
        _reach = new int[statements.Count];
        _left = statements.Count;
        Order();
        for (var at = statements.Count - 1; at >= 0; at--)
            _reach[at] = 1 + _after[at].Select(after => _reach[after]).DefaultIfEmpty(0).Max();

        for (var at = 0; at < statements.Count; at++)
            if (_waits[at] == 0)
                Offer(at);
    }

    /// <summary>
    ///     Returns the statements in pairs of one shape or of two operations on words. One without a partner stands
    ///     alone.
    /// </summary>
    public static IEnumerable<(FacedStatement? Front, FacedStatement? Back)> Of(
        IReadOnlyList<FacedStatement> front, IReadOnlyList<FacedStatement> back)
    {
        FacedSchedule[] sides = [new(front), new(back)];
        while (sides[0]._left + sides[1]._left > 0)
        {
            var shape = sides[0]._ready.Keys.Where(sides[1]._ready.ContainsKey)
                .OrderByDescending(one => sides[0]._ready[one].Max.Reach + sides[1]._ready[one].Max.Reach)
                .ThenBy(one => one, StringComparer.Ordinal)
                .FirstOrDefault();
            if (shape is not null)
            {
                yield return (sides[0].Take(shape), sides[1].Take(shape));

                continue;
            }

            if (sides[0].LongestOperation() is { } one && sides[1].LongestOperation() is { } other)
                yield return (sides[0].Take(one), sides[1].Take(other));
            else if (sides[0].Longest() >= sides[1].Longest()) yield return (sides[0].TakeLongest(), null);
            else yield return (null, sides[1].TakeLongest());
        }
    }

    private string? LongestOperation()
    {
        return _ready.Where(ready => _statements[ready.Value.Max.At].IsWordOperation)
            .OrderByDescending(ready => ready.Value.Max.Reach)
            .ThenBy(ready => ready.Key, StringComparer.Ordinal)
            .Select(ready => ready.Key)
            .FirstOrDefault();
    }

    private int Longest()
    {
        return _ready.Values.Select(ready => ready.Max.Reach).DefaultIfEmpty(0).Max();
    }

    private FacedStatement TakeLongest()
    {
        return Take(_ready.OrderByDescending(ready => ready.Value.Max.Reach)
            .ThenBy(ready => ready.Key, StringComparer.Ordinal).First().Key);
    }

    private FacedStatement Take(string shape)
    {
        var ready = _ready[shape];
        var (reach, at) = ready.Max;
        ready.Remove((reach, at));
        if (ready.Count == 0) _ready.Remove(shape);

        _left--;
        foreach (var after in _after[at])
            if (--_waits[after] == 0)
                Offer(after);

        return _statements[at];
    }

    private void Offer(int at)
    {
        var shape = _statements[at].Shape;
        if (!_ready.TryGetValue(shape, out var ready)) _ready[shape] = ready = [];

        ready.Add((_reach[at], at));
    }

    private void Order()
    {
        Dictionary<CilLocalVariable, int> written = new(ReferenceEqualityComparer.Instance);
        Dictionary<CilLocalVariable, List<int>> read = new(ReferenceEqualityComparer.Instance);
        var effect = -1;
        for (var at = 0; at < _statements.Count; at++)
        {
            HashSet<int> before = [];
            foreach (var instruction in _statements[at].Instructions)
            {
                if (instruction.Operand is not CilLocalVariable local) continue;

                if (written.TryGetValue(local, out var write)) before.Add(write);
                if (instruction.OpCode.Code is not CilCode.Ldloc && read.TryGetValue(local, out var reads))
                    before.UnionWith(reads);
            }

            if (!_statements[at].IsPure)
            {
                if (effect >= 0) before.Add(effect);

                effect = at;
            }

            before.Remove(at);
            foreach (var one in before) _after[one].Add(at);

            _waits[at] = before.Count;
            foreach (var instruction in _statements[at].Instructions)
            {
                if (instruction.Operand is not CilLocalVariable local) continue;

                if (!read.TryGetValue(local, out var reads)) read[local] = reads = [];

                if (instruction.OpCode.Code is CilCode.Ldloc)
                {
                    reads.Add(at);

                    continue;
                }

                written[local] = at;
                reads.Clear();
            }
        }
    }
}
