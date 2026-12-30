namespace CyutieVM.Core.Vm.TinyVm;

/// <summary>Writes a program and the state it runs against as a run of flat cells.</summary>
internal static class Image
{
    internal const int WordsBase = 0;

    internal const int DestinationOffsetsBase = 1;

    internal const int SourceOffsetsBase = 2;

    internal const int DestinationLiteralsBase = 3;

    internal const int SourceLiteralsBase = 4;

    /// <summary>The number of instruction bands in an image. Their order is chosen per build.</summary>
    internal const int InstructionBands = 5;

    internal const int RegistersBase = 5;

    internal const int MemoryBase = 6;

    /// <summary>Where the run stopped. The interpreter writes it and the host reports it.</summary>
    internal const int StopPosition = 12;

    /// <summary>How many instructions the program has.</summary>
    internal const int Count = 7;

    /// <summary>How many cells the program's address space has.</summary>
    internal const int Cells = 8;

    /// <summary>The register the result is left in.</summary>
    internal const int ReturnAddress = 9;

    internal const int Entry = 10;

    /// <summary>How the run ended. The interpreter writes it and the host reads it.</summary>
    internal const int Status = 11;

    /// <summary>Where the dispatch permutations for opcodes start.</summary>
    internal const int TablesBase = 13;

    /// <summary>The region returned by the last fetch.</summary>
    internal const int RegionIndex = 14;

    /// <summary>
    ///     The bounds of the last fetched region. Its first instruction is in the high half and one past its last in
    ///     the low half.
    /// </summary>
    internal const int RegionEnd = 15;

    /// <summary>The position a driven body is sent to and the one it stopped at.</summary>
    internal const int Position = 16;

    internal const int HeaderCells = 17;

    internal const long Exited = 0;

    /// <summary>The run ended on a word that holds no instruction.</summary>
    internal const long BadInstruction = 1;

    /// <summary>The run ended on an address outside the program's own memory.</summary>
    internal const long OutOfRange = 3;

    internal const long NoRegion = 4;

    internal static long[] Build(
        int count,
        int entry,
        RegisterLayout draw,
        MemoryMap memory,
        HeaderLayout header,
        int cells,
        long heapBase,
        long heapLimit,
        long at,
        long[] tables)
    {
#if VMGUARDS
        if (draw is null) throw new ArgumentNullException(nameof(draw));
        if (tables is null) throw new ArgumentNullException(nameof(tables));
        if (header is null) throw new ArgumentNullException(nameof(header));
        if (count == 0)
            throw new ArgumentException("An empty program has nothing to lay out.", nameof(count));
#endif

        var memoryBase = at + HeaderCells + ((long)InstructionBands * count) + draw.RegisterCount
                         + (Key.TableCount * Key.WordsPerTable);

        var image = new long[memoryBase + cells - at];

        WriteHeader(image, count, entry, draw, header, cells, at, tables, memoryBase);

        // Seeds the program break that a lifted allocation reads.
        image[(int)(memoryBase - at) + memory.HeapCursorCell] = heapBase;
        image[(int)(memoryBase - at) + memory.HeapLimitCell] = heapLimit;

        return image;
    }

    internal static int HeadLength(int count, RegisterLayout draw)
    {
#if VMGUARDS
        if (draw is null) throw new ArgumentNullException(nameof(draw));
#endif

        return HeaderCells + (InstructionBands * count) + draw.RegisterCount + (Key.TableCount * Key.WordsPerTable);
    }

    /// <summary>Writes an image without its memory for a run that reads memory written elsewhere.</summary>
    internal static long[] BuildHead(
        int count, int entry, RegisterLayout draw, HeaderLayout header, int cells, long at, long[] tables,
        long memoryBase)
    {
#if VMGUARDS
        if (draw is null) throw new ArgumentNullException(nameof(draw));
        if (tables is null) throw new ArgumentNullException(nameof(tables));
        if (header is null) throw new ArgumentNullException(nameof(header));
        if (count == 0)
            throw new ArgumentException("An empty program has nothing to lay out.", nameof(count));
#endif

        var image = new long[HeadLength(count, draw)];

        WriteHeader(image, count, entry, draw, header, cells, at, tables, memoryBase);

        return image;
    }

    private static void WriteHeader(
        long[] image, int count, int entry, RegisterLayout draw, HeaderLayout header, int cells, long at,
        long[] tables, long memoryBase)
    {
        // The bands are placed in the order chosen for the build. In field order their bases would always be one
        // program length apart.
        var n = count;
        var bands = at + HeaderCells;
        var words = bands + ((long)header.Band(WordsBase) * n);
        var destinationOffsets = bands + ((long)header.Band(DestinationOffsetsBase) * n);
        var sourceOffsets = bands + ((long)header.Band(SourceOffsetsBase) * n);
        var destinationLiterals = bands + ((long)header.Band(DestinationLiteralsBase) * n);
        var sourceLiterals = bands + ((long)header.Band(SourceLiteralsBase) * n);
        var registers = bands + ((long)InstructionBands * n);
        var tabs = registers + draw.RegisterCount;

        image[header.CellOf(WordsBase)] = words;
        image[header.CellOf(DestinationOffsetsBase)] = destinationOffsets;
        image[header.CellOf(SourceOffsetsBase)] = sourceOffsets;
        image[header.CellOf(DestinationLiteralsBase)] = destinationLiterals;
        image[header.CellOf(SourceLiteralsBase)] = sourceLiterals;
        image[header.CellOf(RegistersBase)] = registers;
        image[header.CellOf(TablesBase)] = tabs;
        image[header.CellOf(MemoryBase)] = memoryBase;
        image[header.CellOf(Count)] = n;
        image[header.CellOf(Cells)] = cells;
        image[header.CellOf(ReturnAddress)] = draw.ReturnAddress;
        image[header.CellOf(Entry)] = entry;
        image[header.CellOf(Status)] = Exited;

        for (var t = 0; t < Key.TableCount * Key.WordsPerTable && t < tables.Length; t++)
            image[(int)(tabs - at) + t] = tables[t];
    }
}
