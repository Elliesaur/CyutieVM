using CyutieVM.Core.Vm.TinyVm;
namespace CyutieVM.Core.Vm.Dispatch;

/// <summary>Provides keyed and shifting opcode dispatch with no single static opcode table.</summary>
public sealed class KeyedDispatch
{
    /// <summary>The number of semantics and the width of every permutation table.</summary>
    public const int OpcodeCount = Key.OpcodeCount;

    /// <summary>The number of tables a build generates by default.</summary>
    public const int DefaultTableCount = 8;

    private readonly byte[][] _permutationTables;
    private readonly ulong _seed;

    /// <summary>Initializes a dispatch over a family of permutation tables.</summary>
    /// <param name="permutationTables">The permutation tables mapping raw opcodes to semantics.</param>
    /// <param name="seed">The build seed each region's key is derived from.</param>
    /// <exception cref="ArgumentNullException">
    ///     Occurs when <paramref name="permutationTables" /> is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">
    ///     Occurs when the family is empty or a table is not a permutation of the semantics.
    /// </exception>
    public KeyedDispatch(byte[][] permutationTables, ulong seed)
    {
#if VMGUARDS
            if (permutationTables is null) throw new ArgumentNullException(nameof(permutationTables));
            if (permutationTables.Length == 0)
                throw new ArgumentException("A dispatch family needs at least one table.", nameof(permutationTables));

            foreach (var table in permutationTables)
                if (!IsPermutation(table))
                    throw new ArgumentException(
                        "Every dispatch table must be a permutation of the semantics a table entry can name.",
                        nameof(permutationTables));
#endif

        _permutationTables = permutationTables;
        _seed = seed;
    }

    /// <summary>Reads a stored byte back to the semantic its position names.</summary>
    /// <param name="rawOpcode">The byte stored in the container.</param>
    /// <param name="regionIndex">The index of the region the instruction sits in.</param>
    /// <param name="offset">The instruction's offset from that region's first instruction.</param>
    /// <returns>The semantic that byte has at that position.</returns>
    public Opcode Resolve(byte rawOpcode, int regionIndex, int offset)
    {
#if VMGUARDS
            if (rawOpcode >= OpcodeCount)
                throw new ArgumentOutOfRangeException(
                    nameof(rawOpcode),
                    $"Raw opcode {rawOpcode} is outside the {OpcodeCount} a dispatch permutation covers.");
#endif

        return (Opcode)TableAt(regionIndex, offset)[rawOpcode];
    }

    /// <summary>Gets the raw byte that resolves to <paramref name="semantic" /> at the given position.</summary>
    /// <param name="semantic">The meaning the emitted byte must carry.</param>
    /// <param name="regionIndex">The index of the region the instruction sits in.</param>
    /// <param name="offset">The instruction's offset from that region's first instruction.</param>
    /// <returns>The raw byte to emit.</returns>
    /// <exception cref="InvalidOperationException">Occurs when no raw byte maps to that semantic.</exception>
    public byte Encode(Opcode semantic, int regionIndex, int offset)
    {
#if VMGUARDS
            if ((byte)semantic >= OpcodeCount)
                throw new ArgumentOutOfRangeException(
                    nameof(semantic),
                    $"Semantic {semantic} is outside the {OpcodeCount} a dispatch permutation covers. "
                    + "A slot must be substituted for it before this encoder runs.");
#endif

        var table = TableAt(regionIndex, offset);

        for (byte raw = 0; raw < OpcodeCount; raw++)
            if (table[raw] == (byte)semantic)
                return raw;

#if VMGUARDS
            throw new InvalidOperationException(
                $"No raw byte resolves to {semantic}. A table is not a permutation.");
#else
        throw new InvalidOperationException();
#endif
    }

    /// <summary>Gets the key a region's instructions are read under.</summary>
    /// <param name="seed">The build seed.</param>
    /// <param name="regionIndex">The region's index.</param>
    /// <returns>That region's key.</returns>
    public static ulong RegionKey(ulong seed, int regionIndex)
    {
        return Advance(unchecked(seed + ((uint)regionIndex * 0xAC25E152ECBC26BBUL)), seed);
    }

    private byte[] TableAt(int regionIndex, int offset)
    {
        var key = Advance(
            unchecked(RegionKey(_seed, regionIndex) + ((uint)offset * Key.Step(_seed))),
            _seed);
        return _permutationTables[(int)(key % (ulong)_permutationTables.Length)];
    }

    /// <summary>Advances the rolling state one step.</summary>
    /// <param name="state">The state to advance.</param>
    /// <param name="seed">The build seed whose chosen values the step mixes by.</param>
    /// <returns>The next state.</returns>
    public static ulong Advance(ulong state, ulong seed)
    {
        return Key.Mix(state, Key.Step(seed), Key.First(seed), Key.Second(seed));
    }

    /// <summary>Builds a family of permutation tables from the build seed.</summary>
    /// <param name="seed">The build seed the tables are derived from.</param>
    /// <param name="tableCount">The number of permutation tables to generate.</param>
    /// <returns>A new <see cref="KeyedDispatch" /> over the generated tables.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     Occurs when <paramref name="tableCount" /> is not positive.
    /// </exception>
    public static KeyedDispatch FromSeed(ulong seed, int tableCount)
    {
#if VMGUARDS
            if (tableCount <= 0)
                throw new ArgumentOutOfRangeException(nameof(tableCount), "A dispatch family needs at least one table.");
#endif

        var tables = new byte[tableCount][];
        for (var i = 0; i < tableCount; i++)
            tables[i] = Shuffle(unchecked(seed + ((ulong)i * Key.Step(seed))), seed);

        return new KeyedDispatch(tables, seed);
    }

    private static byte[] Shuffle(ulong state, ulong seed)
    {
        var table = new byte[OpcodeCount];
        for (byte i = 0; i < OpcodeCount; i++)
            table[i] = i;

        var rolling = Advance(state, seed);
        for (var i = OpcodeCount - 1; i > 0; i--)
        {
            var j = (int)(rolling % (ulong)(i + 1));
            (table[i], table[j]) = (table[j], table[i]);
            rolling = Advance(rolling, seed);
        }

        return table;
    }

    private static bool IsPermutation(byte[]? table)
    {
        if (table is null || table.Length != OpcodeCount) return false;

        var seen = new bool[OpcodeCount];
        foreach (var value in table)
        {
            if (value >= OpcodeCount || seen[value]) return false;
            seen[value] = true;
        }

        return true;
    }
}
