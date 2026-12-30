using CyutieVM.Core.Crypto.Primitives;

namespace CyutieVM.Core.Compile.Builder;

/// <summary>Represents the bit positions in the flags word chosen for one build.</summary>
internal sealed class FlagLayout
{
    private const int ConditionCount = 4;

    private readonly int[] _positions;

    private FlagLayout(int[] positions)
    {
        _positions = positions;
    }

    internal static FlagLayout Canonical { get; } = new([0, 1, 2, 3]);

    internal int Zero => _positions[0];

    internal int Sign => _positions[1];

    internal int Overflow => _positions[2];

    /// <summary>Gets the position of the bit set by a carry or a borrow.</summary>
    internal int Carry => _positions[3];

    internal static FlagLayout FromSeed(ulong buildSeed)
    {
        if (buildSeed == 0) return Canonical;

        var positions = new int[ConditionCount];
        var taken = 0UL;
        var random = new SeededRandom(buildSeed);

        for (var condition = 0; condition < ConditionCount; condition++)
        {
            int position;
            do position = random.Next(64);
            while ((taken & (1UL << position)) != 0);

            taken |= 1UL << position;
            positions[condition] = position;
        }

        return new FlagLayout(positions);
    }

    internal static long Bit(int position)
    {
        return unchecked(1L << position);
    }
}
