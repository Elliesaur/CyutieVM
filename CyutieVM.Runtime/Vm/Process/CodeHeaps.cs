using System.Runtime.CompilerServices;

namespace CyutieVM.Core.Vm;

/// <summary>
///     Represents the memory the runtime compiles into. Each piece is filled from its start and holds nothing past its
///     last code.
/// </summary>
public sealed class CodeHeaps
{
    /// <summary>The number of words of the runtime's object that are searched for the newest record.</summary>
    public const int Searched = 64;

    /// <summary>The size of a record in words and the positions of its fields.</summary>
    private const int Words = 7;
    private const int HeapAt = 1;
    private const int FirstAt = 2;
    private const int EndAt = 3;
    private const int BaseAt = 4;
    private const int MarksAt = 5;
    private const int SizeAt = 6;

    /// <summary>The number of words read from the object of a heap.</summary>
    private const int Described = 12;

    /// <summary>Limits the walk in case the records form a circle.</summary>
    private const int Most = 1 << 16;

    private readonly ProcessMaps _maps;
    private readonly MemoryPages _pages;
    private readonly ProcessMemory _memory;

    /// <summary>Initializes the heaps before any of them is read.</summary>
    /// <param name="maps">What the system says about the memory.</param>
    /// <param name="pages">The memory as this look sees it.</param>
    /// <param name="memory">The memory itself.</param>
    public CodeHeaps(ProcessMaps maps, MemoryPages pages, ProcessMemory memory)
    {
        _maps = maps;
        _pages = pages;
        _memory = memory;
    }

    /// <summary>Counts the heaps that hold something behind their last code.</summary>
    /// <param name="holder">The words of the object of the runtime that leads to the newest record.</param>
    public ulong CountUsedBehindCode(long[] holder)
    {
        var runtime = _maps.NameAtAddress(holder[0]);
        var found = 0UL;
        foreach (var record in ListRecords(holder))
            if (HoldsMore(record, runtime))
                found++;

        return found;
    }

    /// <summary>
    ///     Lists where each heap starts, where its next code will be and where the runtime marks its contents.
    /// </summary>
    /// <param name="holder">The words of the object of the runtime that leads to the newest record.</param>
    public List<(long Start, long End, long Marks)> List(long[] holder)
    {
        var runtime = _maps.NameAtAddress(holder[0]);
        List<(long Start, long End, long Marks)> heaps = [];
        foreach (var at in ListRecords(holder))
        {
            var record = new long[Words];
            if (IsOrdinary(_pages, at, record, runtime)) heaps.Add((record[BaseAt], record[EndAt], record[MarksAt]));
        }

        return heaps;
    }

    private List<long> ListRecords(long[] holder)
    {
        List<long> records = [];
        var record = new long[Words];
        foreach (var word in holder)
        {
            for (var at = word; records.Count < Most && _pages.Fill(at, record) && IsRecord(record); at = record[0])
                records.Add(at);

            if (records.Count > 0) break;
        }

        return records;
    }

    // Heaps for dynamic methods reuse their memory in any order. Only the object of such a heap points back to the
    // record. That object starts with the address of a table in the runtime until it is dropped.
    private bool IsOrdinary(MemoryPages pages, long at, long[] record, string runtime)
    {
        var heap = new long[Described];

        return pages.Fill(at, record) && IsRecord(record) && pages.Fill(record[HeapAt], heap)
               && _maps.NameAtAddress(heap[0]) == runtime && Array.IndexOf(heap, at) < 0;
    }

    private bool IsRecord(long[] record)
    {
        var start = record[BaseAt];
        if (start <= 0 || start % Environment.SystemPageSize != 0) return false;
        if (record[FirstAt] < start || record[FirstAt] - start >= Environment.SystemPageSize) return false;
        if (record[EndAt] < record[FirstAt] || record[EndAt] - start > record[SizeAt]) return false;

        var marks = _maps.Find(record[MarksAt]);
        var code = _maps.Find(start);

        return marks >= 0 && _maps.Allows(marks, 'w') && code >= 0 && _maps.Allows(code, 'x');
    }

    // Everything is read again last because the runtime moves the end before it writes code. It may also drop the heap
    // meanwhile.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private bool HoldsMore(long at, string runtime)
    {
        var record = new long[Words];
        if (!IsOrdinary(_pages, at, record, runtime)) return false;

        var start = record[BaseAt];
        var limit = Math.Min(start + record[SizeAt], _maps.EndOf(_maps.Find(start)));
        var word = new long[1];
        var last = 0L;
        for (var next = Aligned(record[EndAt]); next < limit && _pages.Fill(next, word); next += sizeof(long))
            if (word[0] != 0)
                last = next;

        return last != 0 && IsOrdinary(new MemoryPages(_maps, _memory), at, record, runtime)
               && record[BaseAt] == start && last >= Aligned(record[EndAt]);
    }

    private static long Aligned(long address)
    {
        return (address + sizeof(long) - 1) & -sizeof(long);
    }
}
