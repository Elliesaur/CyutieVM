using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Executed;

/// <summary>The records of one executed program and the table that finds them.</summary>
internal sealed class ExecutedTable
{
    public ExecutedTable(
        MeaningProgram program,
        ApiMethod routine,
        long salt,
        ulong multiplier,
        int bits,
        long sealedKey,
        IReadOnlyList<(long Key, long[] Words)> records)
    {
        Program = program;
        Routine = routine;
        Salt = salt;
        Multiplier = multiplier;
        Bits = bits;
        LockedKey = sealedKey;
        Records = records;
    }

    public MeaningProgram Program { get; }

    /// <summary>Gets the routine that covers every position of the program.</summary>
    public ApiMethod Routine { get; }

    public long Salt { get; }

    /// <summary>Gets the odd value a salted position is multiplied by.</summary>
    public ulong Multiplier { get; }

    /// <summary>Gets the number of top bits of the product that name an entry.</summary>
    public int Bits { get; }

    /// <summary>Gets the key the records are read under. Zero means no secret seals them.</summary>
    public long LockedKey { get; }

    /// <summary>Gets each record with the salted position it is found by.</summary>
    public IReadOnlyList<(long Key, long[] Words)> Records { get; }

    public int Words => 1 << Bits;

    public int Entry(long key)
    {
        return Entry(key, Multiplier, Bits);
    }

    public static int Entry(long key, ulong multiplier, int bits)
    {
        return (int)(unchecked((ulong)key * multiplier) >> (64 - bits));
    }
}
