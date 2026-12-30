using System.Runtime.InteropServices;

namespace CyutieVM.Core.Vm;

/// <summary>
///     Represents the memory of this process as one look sees it. Each page is read once through the system because
///     another thread may free it at any time.
/// </summary>
public sealed class MemoryPages
{
    private const int Words = 512;

    private const int Size = Words * sizeof(long);

    private readonly ProcessMaps _maps;
    private readonly ProcessMemory _memory;
    private readonly Dictionary<long, long[]> _pages = [];

    /// <summary>Initializes the memory before any page is read.</summary>
    /// <param name="maps">What the system says about it.</param>
    /// <param name="memory">The memory itself.</param>
    public MemoryPages(ProcessMaps maps, ProcessMemory memory)
    {
        _maps = maps;
        _memory = memory;
    }

    /// <summary>Fills an array with the words at an address and determines whether all of them could be read.</summary>
    public bool Fill(long address, long[] words)
    {
        if (address <= 0 || address % sizeof(long) != 0) return false;

        for (var filled = 0; filled < words.Length;)
        {
            var at = address + filled * sizeof(long);
            var first = (int)(at % Size) / sizeof(long);
            var page = PageAt(at - at % Size);
            if (page.Length != Words) return false;

            var count = Math.Min(Words - first, words.Length - filled);
            Array.Copy(page, first, words, filled, count);
            filled += count;
        }

        return true;
    }

    // An unreadable page is cached as an empty array.
    private long[] PageAt(long start)
    {
        if (_pages.TryGetValue(start, out var known)) return known;

        long[] page = [];
        var piece = _maps.Find(start);
        if (piece >= 0 && _maps.Allows(piece, 'r'))
            try
            {
                var held = new long[Words];
                if (_memory.Read(MemoryMarshal.AsBytes(held.AsSpan()), start) == Size) page = held;
            }
            catch (IOException)
            {
                // The memory was freed meanwhile.
            }

        _pages[start] = page;

        return page;
    }
}
