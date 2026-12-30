using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Assigns each stretch of a program to a slot and provides the values each slot decodes with.</summary>
internal sealed class VariantAssignment
{
    private const ulong Domain = 0x57_45_41_56_45_44_4D_50UL;

    private const ulong Mixing = 0x53_4C_4F_54_57_4F_52_44UL;

    private readonly int[] _begins;
    private readonly int[] _reads;
    private readonly int _operations;

    private VariantAssignment(ulong seed, SlotRun run, int operations, int[] begins, int[] reads)
    {
        Seed = seed;
        Run = run;
        _operations = operations;
        _begins = begins;
        _reads = reads;
    }

    public ulong Seed { get; }

    public SlotRun Run { get; }

    public static VariantAssignment Choose(ulong seed, SlotRun run, int operations)
    {
        if (operations < 1)
            throw new EmissionException(
                $"A program must have at least one operation but {operations} were given.");

        var stretches = Math.Min(run.Count, operations);
        var begins = new int[stretches];
        for (var stretch = 0; stretch < stretches; stretch++)
            begins[stretch] = (int)((long)stretch * operations / stretches);

        var chosen = Permuted(new WordStream(seed, Domain), run.Count);
        var reads = chosen[..stretches];
        AssertEverySlotReads(run, operations, reads);

        return new VariantAssignment(seed, run, operations, begins, reads);
    }

    public int SlotOf(int operation)
    {
        if (operation < 0 || operation >= _operations)
            throw new ArgumentOutOfRangeException(
                nameof(operation), operation, $"This variant divides a program of {_operations} operations.");

        var stretch = _begins.Length - 1;
        while (stretch > 0 && _begins[stretch] > operation) stretch--;

        return _reads[stretch];
    }

    /// <summary>Returns the value that a requirement uses to choose its decoding in a slot.</summary>
    public ulong WordFor(Requirement requirement, int slot, string purpose)
    {
        if (purpose.Length == 0)
            throw new ArgumentException("A purpose is required.", nameof(purpose));
        if (slot < 0)
            throw new ArgumentOutOfRangeException(nameof(slot), slot, "A slot cannot be negative.");

        return new WordStream(Seed, Mixed(requirement, slot, purpose) ^ Mixing).Next();
    }

    private static int[] Permuted(WordStream words, int count)
    {
        List<int> left = [];
        for (var slot = 0; slot < count; slot++) left.Add(slot);

        var chosen = new int[count];
        for (var at = 0; at < count; at++)
        {
            var taken = (int)(words.Next() % (ulong)left.Count);
            chosen[at] = left[taken];
            left.RemoveAt(taken);
        }

        if (count < 2) return chosen;

        for (var at = 0; at < count; at++)
            if (chosen[at] != at)
                return chosen;

        for (var at = 0; at < count; at++) chosen[at] = (at + 1) % count;

        return chosen;
    }

    private static void AssertEverySlotReads(SlotRun run, int operations, int[] reads)
    {
        if (operations < run.Count) return;

        HashSet<int> reading = [.. reads];
        for (var slot = 0; slot < run.Count; slot++)
        {
            if (reading.Contains(slot)) continue;

            throw new EmissionException(
                $"This variant divides {operations} operations between {run.Count} slots but slot {slot} reads none of "
                + "them.");
        }
    }

    private static ulong Mixed(Requirement requirement, int slot, string purpose)
    {
        return SeededRandom.Hash(SeededRandom.Hash((ulong)(int)requirement, (uint)slot), purpose);
    }
}
