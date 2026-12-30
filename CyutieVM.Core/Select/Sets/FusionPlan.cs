using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select.Sets;

internal sealed class FusionPlan : IEquatable<FusionPlan>
{
    private readonly Dictionary<Opcode, FusedRun> _minted;

    private FusionPlan(
        Dictionary<Opcode, FusedRun> minted, IReadOnlyList<(string Name, int Count)> census, int reserved)
    {
        _minted = minted;
        Census = census;
        Reserved = reserved;
    }

    /// <summary>Gets a plan that fuses nothing and reserves no position.</summary>
    public static FusionPlan None { get; } = new([], [], 0);

    public int Reserved { get; }

    /// <summary>Creates a plan that reserves positions and fills none for a first compile.</summary>
    public static FusionPlan Unfilled(int reserved)
    {
        return new FusionPlan([], [], Math.Max(reserved, 0));
    }

    public static FusionPlan Of(
        IReadOnlyList<string> minted, IReadOnlyList<(string Name, int Count)> census, int reserved)
    {
        var fusedRuns = new Dictionary<Opcode, FusedRun>();
        foreach (var name in minted)
        {
            var named = FusedRun.Vocabulary
                .Where(one => string.Equals(one.Name, name, StringComparison.Ordinal))
                .ToList();

            if (named.Count == 0)
                throw new NotSupportedException($"'{name}' is not a run this build knows how to fuse.");

            if (named.Count > 1)
                throw new NotSupportedException(
                    $"'{name}' names more than one run and reading a plan back cannot say which it meant.");

            var fusedRun = named[0];

            fusedRuns[fusedRun.Idiom] = fusedRun;
        }

        return new FusionPlan(fusedRuns, [.. census], Math.Max(reserved, 0));
    }

    /// <summary>Gets the added operations in the order they are appended to a set.</summary>
    public IReadOnlyList<OperationDefinition> Operations =>
        [.. _minted.Values.OrderBy(fusedRun => fusedRun.Idiom).Select(fusedRun => fusedRun.Operation())];

    public IReadOnlyList<(string Name, int Count)> Census { get; }

    public bool IsEmpty => _minted.Count == 0;

    public static FusionPlan From(
        IReadOnlyList<Instruction> code,
        IReadOnlySet<int> entered,
        FusionLimits limits,
        int positions)
    {
        if (limits.PacksSeveralOperations)
            throw new NotSupportedException(
                "This build requests several operations in one instruction. An instruction has one destination and a "
                + "term is an expression over two values and not an iteration. A run writing more than one place "
                + "cannot be encoded. Fuse runs sharing a destination or widen the instruction format first.");

        // Declared runs are counted even when discovery does not find them.
        List<FusedRun> pool = [.. FusedRun.Vocabulary, .. FusionCandidates.From(code, entered, limits)];

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var eligible = new List<FusedRun>();
        foreach (var fusedRun in pool)
        {
            if (fusedRun.Run.Count > limits.MostInstructionsFused) continue;

            counts[fusedRun.Name] = Occurrences(code, entered, fusedRun);
            eligible.Add(fusedRun);
        }

        // Ranked by instructions saved. Ties break by name to keep the output deterministic.
        eligible.Sort((left, right) =>
        {
            var saving = (counts[right.Name] * (right.Run.Count - 1))
                .CompareTo(counts[left.Name] * (left.Run.Count - 1));

            return saving != 0 ? saving : string.CompareOrdinal(left.Name, right.Name);
        });

        var minted = new Dictionary<Opcode, FusedRun>();
        foreach (var fusedRun in eligible)
        {
            if (minted.Count >= positions) break;
            if (counts[fusedRun.Name] < limits.FewestOccurrences) continue;

            minted[fusedRun.Idiom] = fusedRun;
        }

        return new FusionPlan(minted, [.. counts.Select(one => (one.Key, one.Value))], Math.Max(positions, 0));
    }

    /// <summary>Returns every position of a program that something reaches other than by falling into it.</summary>
    public static IReadOnlySet<int> Entered(IReadOnlyList<Instruction> code, IReadOnlyList<int> regions)
    {
        var entered = new HashSet<int>(regions);
        foreach (var one in code)
        {
            Reached(one.Dst, entered);
            if (one.HasSrc) Reached(one.Src, entered);
        }

        return entered;
    }

    /// <summary>
    ///     Determines whether another plan holds back the same positions and provides the same runs from the same
    ///     census.
    /// </summary>
    public bool Equals(FusionPlan? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;

        if (Reserved != other.Reserved
            || _minted.Count != other._minted.Count
            || !Census.SequenceEqual(other.Census))
            return false;

        foreach (var (idiom, fusedRun) in _minted)
            if (!other._minted.TryGetValue(idiom, out var theirs)
                || !string.Equals(fusedRun.Name, theirs.Name, StringComparison.Ordinal))
                return false;

        return true;
    }

    public override bool Equals(object? obj)
    {
        return Equals(obj as FusionPlan);
    }

    public override int GetHashCode()
    {
        var held = new HashCode();
        held.Add(Reserved);
        held.Add(_minted.Count);
        foreach (var (name, count) in Census)
        {
            held.Add(name, StringComparer.Ordinal);
            held.Add(count);
        }

        return held.ToHashCode();
    }

    private static void Reached(Operand operand, HashSet<int> entered)
    {
        if (operand.Kind == OperandKind.Target && !operand.IsIndirect)
            entered.Add(operand.Offset);
    }

    private static int Occurrences(
        IReadOnlyList<Instruction> code, IReadOnlySet<int> entered, FusedRun fusedRun)
    {
        var found = 0;
        var at = 0;
        while (at + fusedRun.Run.Count <= code.Count)
        {
            if (!fusedRun.MatchesAt(code, at) || Entered(entered, at, fusedRun.Run.Count))
            {
                at++;

                continue;
            }

            found++;
            at += fusedRun.Run.Count;
        }

        return found;
    }

    private static bool Entered(IReadOnlySet<int> entered, int at, int length)
    {
        for (var step = 1; step < length; step++)
            if (entered.Contains(at + step))
                return true;

        return false;
    }
}
