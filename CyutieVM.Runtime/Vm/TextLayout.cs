namespace CyutieVM.Core.Vm;

/// <summary>Lays out a program's string literals as cells.</summary>
public static class TextLayout
{
    /// <summary>The byte that a pool entry starts with when it is a run of array cells.</summary>
    public const byte RunMark = 0xFF;

    /// <summary>How many cells the region reserves for the sign of a negative number.</summary>
    public const int SignCharacterCells = 8;

    /// <summary>The number of cells reserved above the literals for the sign and its length.</summary>
    public const int SignCells = 1 + SignCharacterCells;

    /// <summary>Returns where the length of a negative number's sign is kept.</summary>
    /// <param name="cells">How many cells the address space has.</param>
    /// <returns>The address of that cell.</returns>
    public static long SignLengthAddress(int cells)
    {
        return cells - SignCells;
    }

    /// <summary>Returns where the characters of the negative sign are stored.</summary>
    /// <param name="cells">How many cells the address space has.</param>
    /// <returns>The address of the first of them.</returns>
    public static long SignCharactersAddress(int cells)
    {
        return cells - SignCells + 1;
    }

    /// <summary>Returns the characters of the negative sign on the running system.</summary>
    /// <returns>Its characters.</returns>
    public static string SignCharacters()
    {
        var written = (-1).ToString();

        return written.Substring(0, written.Length - 1);
    }

    /// <summary>Returns the length of the negative sign on the running system.</summary>
    /// <returns>The number of characters.</returns>
    public static long SignLength()
    {
        return (-1).ToString().Length - 1;
    }

    /// <summary>Counts the cells a program's literals occupy together.</summary>
    /// <param name="literals">The literals in the order the pool interned them.</param>
    /// <returns>The cell count. It is never zero because the cells for the sign are always present.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="literals" /> is <c>null</c>.</exception>
    public static int Cells(IReadOnlyList<string> literals)
    {
#if VMGUARDS
        if (literals is null) throw new ArgumentNullException(nameof(literals));
#endif

        var cells = SignCells;

        // A literal is laid out like an array. Its header comes first and its characters follow.
        for (var i = 0; i < literals.Count; i++)
            cells += MemoryMap.ArrayElementBase + literals[i].Length;

        return cells;
    }

    /// <summary>Counts how many cells one string literal occupies.</summary>
    /// <param name="literal">The literal.</param>
    /// <returns>An array's header and one cell per character.</returns>
    public static int ExtentOf(string literal)
    {
#if VMGUARDS
        if (literal is null) throw new ArgumentNullException(nameof(literal));
#endif

        return MemoryMap.ArrayElementBase + literal.Length;
    }

    /// <summary>
    ///     Counts the cells that a program's runs occupy together. A run is a literal string or an array.
    /// </summary>
    /// <param name="extents">How many cells each run takes in the order the runs were interned.</param>
    /// <returns>The cell count. It is never zero because the cells for the sign are always present.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="extents" /> is <c>null</c>.</exception>
    public static int Cells(IReadOnlyList<int> extents)
    {
#if VMGUARDS
        if (extents is null) throw new ArgumentNullException(nameof(extents));
#endif

        var cells = SignCells;
        for (var i = 0; i < extents.Count; i++) cells += extents[i];

        return cells;
    }

    /// <summary>Reads the address one run begins at.</summary>
    /// <param name="cells">How many cells of memory the program has.</param>
    /// <param name="extents">How many cells each run takes. It must reach at least the run asked about.</param>
    /// <param name="index">The index of the run.</param>
    /// <returns>The address of the run's first cell.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="extents" /> is <c>null</c>.</exception>
    public static long AddressOf(int cells, IReadOnlyList<int> extents, int index)
    {
#if VMGUARDS
        if (extents is null) throw new ArgumentNullException(nameof(extents));
#endif

        var below = SignCells;
        for (var i = 0; i <= index; i++) below += extents[i];

        return cells - below;
    }

    /// <summary>Reads the first cell the heap may not pass. The runs lie above it.</summary>
    /// <param name="cells">How many cells of memory the program has.</param>
    /// <param name="extents">How many cells each run in the program takes.</param>
    /// <returns>The limit.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="extents" /> is <c>null</c>.</exception>
    public static int Limit(int cells, IReadOnlyList<int> extents)
    {
        return cells - Cells(extents);
    }

    /// <summary>Reads the address one literal's run begins at.</summary>
    /// <param name="cells">How many cells of memory the program has.</param>
    /// <param name="literals">The literals interned so far. They include the one asked about.</param>
    /// <param name="index">The index of the literal.</param>
    /// <returns>The address of its run. The literal can be read there as an array.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="literals" /> is <c>null</c>.</exception>
    public static long AddressOf(int cells, IReadOnlyList<string> literals, int index)
    {
#if VMGUARDS
        if (literals is null) throw new ArgumentNullException(nameof(literals));
#endif

        var below = SignCells;
        for (var i = 0; i <= index; i++) below += MemoryMap.ArrayElementBase + literals[i].Length;

        return cells - below;
    }

    /// <summary>Reads the first cell the heap may not pass. The literal region lies above it.</summary>
    /// <param name="cells">How many cells of memory the program has.</param>
    /// <param name="literals">Every literal in the program.</param>
    /// <returns>The limit.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="literals" /> is <c>null</c>.</exception>
    public static int Limit(int cells, IReadOnlyList<string> literals)
    {
        return cells - Cells(literals);
    }
}
