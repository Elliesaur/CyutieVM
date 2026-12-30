using System.Runtime.CompilerServices;

namespace CyutieVM.Core.Vm;

/// <summary>
///     Looks for native code between the runtime and its compiler and for the memory such code would lie in.
/// </summary>
public static unsafe partial class CompilerWatch
{
    private const string JitEntry = "getJit";

    private const string VirtualLibrary = "[vdso]";

    /// <summary>The most methods that the table of the compiler has.</summary>
    private const int Slots = 4;

    /// <summary>The number of words from the compiler onwards that identify the one the runtime uses.</summary>
    private const int Described = 4;

    /// <summary>The newest version of the runtime whose objects are known.</summary>
    private const int Newest = 11;

    /// <summary>
    ///     Looks for a compiler of the runtime that is reached through other code and for runtime code that was written
    ///     over. On Linux it also looks for libraries loaded ahead of those the program needs.
    /// </summary>
    public static ulong Compiler(ulong hash)
    {
        return Mix(hash, OperatingSystem.IsWindows() ? FindOnWindows() : FindOnLinux());
    }

    // Each place that looks has its own copy of this class and its own hash here.
    private static ulong Mix(ulong hash, ulong value)
    {
        hash = unchecked((hash ^ value) * 0xD6E8FEB86659FD93UL);

        return hash ^ (hash >> 29);
    }

    private static ulong CountMoved(ProcessMaps maps, int runtime, int jit, nint library, nint compiler)
    {
        return TableMoved(maps, maps.NameOf(jit), compiler) + Replaced(maps, runtime, library, compiler)
               + Misled(maps, jit);
    }

    // The writable memory of a library holds its variables.
    private static List<(long Start, long End)> ListWritten(ProcessMaps maps, ProcessMemory memory, int library)
    {
        return OperatingSystem.IsWindows() ? ListSections(maps, library) : ListSegments(maps, memory, library);
    }

    // The compiler's table and every method in it must lie in the compiler's own file.
    private static ulong TableMoved(ProcessMaps maps, string path, nint compiler)
    {
        var table = *(nint*)compiler;
        if (maps.NameAtAddress(table) != path) return 1;

        for (var slot = 0; slot < Slots; slot++)
        {
            // A version with a shorter table has zero after its last entry.
            var entry = *(nint*)(table + slot * sizeof(long));
            if (entry == 0) break;

            var piece = maps.Find(entry);
            if (piece < 0 || maps.NameOf(piece) != path || !maps.Allows(piece, 'x')) return 1;
        }

        return 0;
    }

    // The runtime reaches its compiler through an object that starts with a runtime table and holds the compiler, its
    // library and then other unset compilers. Every variable is followed to stop a planted object from hiding the real
    // one. The stack is skipped because it holds the locals of this method.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static ulong Replaced(ProcessMaps maps, int runtime, nint library, nint compiler)
    {
        try
        {
            using var memory = new ProcessMemory();
            var pages = new MemoryPages(maps, memory);
            var stack = maps.Find((long)&library);
            var words = new long[CodeHeaps.Searched];
            var isFound = false;

            // Most words are small numbers below the first mapped address.
            var least = maps.StartOf(0);
            foreach (var (start, end) in ListWritten(maps, memory, runtime))
                for (var at = start; at <= end - sizeof(long); at += sizeof(long))
                {
                    var holder = *(long*)at;
                    if (holder < least || !IsObject(maps, holder) || maps.Find(holder) == stack) continue;
                    if (!pages.Fill(holder, words)) continue;
                    if (maps.NameAtAddress(words[0]) != maps.NameOf(runtime)) continue;

                    for (var word = 1; word + Described <= CodeHeaps.Searched; word++)
                    {
                        if (!IsLibrary(maps, pages, words[word + 1], library)) continue;
                        if (!IsCompiler(maps, pages, words[word])) continue;

                        if (words[word] != compiler || words[word + 2] != 0 || words[word + 3] != 0)
                        {
                            // The words read can run past a small object and a compiling thread also has the library on
                            // its stack. Only the real object leads to the compiled code in front of it.
                            if (LeadsToCode(memory, words.AsSpan(0, word).ToArray())) return 1;

                            continue;
                        }

                        if (isFound) continue;

                        if (HoldsOther(maps, pages, memory, holder, words)) return 1;

                        isFound = true;
                    }
                }

            return isFound || Environment.Version.Major > Newest ? 0UL : 1;
        }
        catch (IOException)
        {
            return 1;
        }
        catch (UnauthorizedAccessException)
        {
            return 1;
        }
    }

    // Foreign code could be placed past the last code of a heap or over code that no longer runs.
    private static bool HoldsOther(
        ProcessMaps maps, MemoryPages pages, ProcessMemory memory, long holder, long[] words)
    {
        var heaps = new CodeHeaps(maps, pages, memory);
        var listed = heaps.List(words);
        if (listed.Count == 0)
        {
            // The runtime took more memory for code since the memory was listed.
            var now = new ProcessMaps();
            heaps = new CodeHeaps(now, new MemoryPages(now, memory), memory);
            listed = heaps.List(words);
        }

        return heaps.CountUsedBehindCode(words) > 0 || WrittenCode.IsChanged(memory, holder, listed);
    }

    private static bool LeadsToCode(ProcessMemory memory, long[] words)
    {
        var maps = new ProcessMaps();

        return new CodeHeaps(maps, new MemoryPages(maps, memory), memory).List(words).Count > 0;
    }

    // The compiler calls into objects that its variables point to. Each such object must have its table in read only
    // library memory and no method of it may be generated at run time.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static ulong Misled(ProcessMaps maps, int jit)
    {
        try
        {
            using var memory = new ProcessMemory();
            var pages = new MemoryPages(maps, memory);
            var word = new long[1];
            var least = maps.StartOf(0);
            foreach (var (start, end) in ListWritten(maps, memory, jit))
                for (var at = start; at <= end - sizeof(long); at += sizeof(long))
                {
                    var held = *(long*)at;
                    if (held < least) continue;

                    // Only writable words are followed. What the loader filled in is checked separately.
                    var piece = maps.Find(held);
                    if (piece < 0 || !maps.Allows(maps.Find(at), 'w')) continue;
                    if (IsMade(maps, piece)) return 1;
                    if (!IsAligned(held) || !pages.Fill(held, word)) continue;

                    var table = word[0];
                    if (!IsAligned(table) || !pages.Fill(table, word)) continue;

                    var code = maps.Find(word[0]);
                    if (code < 0 || !maps.Allows(code, 'x')) continue;

                    var lies = maps.Find(table);
                    if (IsMade(maps, code) || maps.Allows(lies, 'w') || !ProcessMaps.IsOnDisk(maps.NameOf(lies)))
                        return 1;
                }

            return 0;
        }
        catch (IOException)
        {
            return 1;
        }
        catch (UnauthorizedAccessException)
        {
            return 1;
        }
    }

    private static bool IsMade(ProcessMaps maps, int piece)
    {
        return maps.Allows(piece, 'x') && !ProcessMaps.IsOnDisk(maps.NameOf(piece))
                                       && maps.NameOf(piece) != VirtualLibrary;
    }

    private static bool IsAligned(long address)
    {
        return address > 0 && (address & (sizeof(long) - 1)) == 0;
    }

    // The runtime's list of all libraries also contains the compiler's library. The word before it there points to no
    // compiler.
    private static bool IsCompiler(ProcessMaps maps, MemoryPages pages, long address)
    {
        var word = new long[1];
        if (!pages.Fill(address, word) || !pages.Fill(word[0], word)) return false;

        var piece = maps.Find(word[0]);

        return piece >= 0 && maps.Allows(piece, 'x');
    }

    private static bool IsObject(ProcessMaps maps, long address)
    {
        if (!IsAligned(address)) return false;

        var piece = maps.Find(address);

        return piece >= 0 && !ProcessMaps.IsFile(maps.NameOf(piece)) && maps.Allows(piece, 'w')
               && !maps.Allows(piece, 'x');
    }

    // The runtime keeps a library as an object that starts with its own address and has the handle behind it.
    private static bool IsLibrary(ProcessMaps maps, MemoryPages pages, long held, nint library)
    {
        if (held == library) return true;
        if (!IsObject(maps, held)) return false;

        var words = new long[2];

        return pages.Fill(held, words) && words[0] == held && words[1] == library;
    }
}
