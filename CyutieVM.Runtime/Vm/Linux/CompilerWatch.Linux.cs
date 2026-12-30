using System.Reflection.Metadata;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CyutieVM.Core.Vm;

public static unsafe partial class CompilerWatch
{
    private const string Runtime = "/libcoreclr.so";

    private const string Jit = "/libclrjit.so";

    private const string StandardLibrary = "libc.so.6";

    private const string Preloaded = "/etc/ld.so.preload";

    private const string Start = "/proc/self/environ";

    private const string Pages = "/proc/self/pagemap";

    /// <summary>What a library starts with.</summary>
    private const uint LibraryMark = 0x464C457F;

    /// <summary>The page bits for a page that is in memory, swapped out or backed by a file.</summary>
    private const ulong Present = 1UL << 63;
    private const ulong Swapped = 1UL << 62;
    private const ulong FromFile = 1UL << 61;

    private const int Block = 1 << 16;

    private static ulong FindOnLinux()
    {
        var maps = new ProcessMaps();
        if (maps.Count == 0) return 1;

        var program = NativeLibrary.GetMainProgramHandle();
        var found = Holes() + (CodeFile.IsTouched(maps) ? 1UL : 0);
        if (IsListed(program, StandardLibrary)) found += LoadedAhead(maps, program) + Unlisted(maps, program);

        // A program with the runtime built in has no file for it.
        var runtime = maps.FindFile(Runtime);
        var jit = maps.FindFile(Jit);
        if (runtime < 0 || jit < 0) return found;

        var library = EntryOf(maps, program, maps.NameOf(jit));
        if (library == 0 || !NativeLibrary.TryGetExport(library, JitEntry, out var export)) return found + 1;

        var early = Early(maps, program, library);
        found += Written(maps, early) + Split(maps);

        // The values the runtime uses are checked last to give code that waits for the file reads little time.
        var compiler = ((delegate* unmanaged<nint>)export)();
        var allowed = Leads(maps, early);
        foreach (var path in early) found += Turned(maps, path, allowed);

        return found + CountMoved(maps, runtime, jit, library, compiler);
    }

    // The loader lists the program, the preloaded libraries and the needed ones in that order. It never loads a library
    // twice. A library that uses the name of another one shows up too.
    private static ulong LoadedAhead(ProcessMaps maps, nint program)
    {
        var needed = NeededBy(program);
        if (needed.Count == 0 || !IsListed(program, needed[0])) return 0;

        // Colons and any white space lie between the names in the file.
        var allowed = KernelFiles.ReadText(Preloaded).Replace(':', ' ')
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        List<string> seen = [];
        var isAhead = true;
        var found = 0UL;
        for (var one = Following(program); one != 0; one = Following(one))
        {
            if (maps.NameAtAddress(TableAt(one)) == VirtualLibrary) continue;

            var path = NameOf(one);
            var name = Path.GetFileName(path);
            if (name == needed[0]) isAhead = false;
            if (needed.Contains(name))
            {
                if (seen.Contains(name)) found++;
                seen.Add(name);
            }
            else if (isAhead && !IsAmong(path, allowed))
            {
                found++;
            }
        }

        return found;
    }

    // A library can remove itself from the loader's list and keep running. The runtime also maps framework assemblies
    // as code and the loader does not list those.
    private static ulong Unlisted(ProcessMaps maps, nint program)
    {
        List<string> seen = [];
        var found = 0UL;
        for (var piece = 0; piece < maps.Count; piece++)
        {
            var name = maps.NameOf(piece);
            if (!maps.Allows(piece, 'x') || !name.StartsWith('/') || seen.Contains(name)) continue;

            seen.Add(name);
            if (StartsLibrary(maps, name) && EntryOf(maps, program, name) == 0) found++;
        }

        return found;
    }

    private static nint EntryOf(ProcessMaps maps, nint program, string path)
    {
        for (var one = program; one != 0; one = Following(one))
            if (maps.NameAtAddress(TableAt(one)) == path)
                return one;

        return 0;
    }

    private static bool StartsLibrary(ProcessMaps maps, string path)
    {
        try
        {
            using var memory = new ProcessMemory();
            var pages = new MemoryPages(maps, memory);
            var words = new long[1];
            for (var piece = 0; piece < maps.Count; piece++)
                if (maps.NameOf(piece) == path && maps.OffsetOf(piece) == 0)
                    return pages.Fill(maps.StartOf(piece), words) && (uint)words[0] == LibraryMark;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }

        return false;
    }

    // The kernel keeps the starting environment variables back to back. Code that hides one leaves an empty entry or an
    // entry without a value.
    private static ulong Holes()
    {
        var entries = KernelFiles.ReadText(Start).Split('\0');
        var found = 0UL;
        for (var at = 0; at < entries.Length - 1; at++)
            if (entries[at].IndexOf('=') < 0)
                found++;

        return found;
    }

    // The libraries that were loaded before the compiler was. No code of the program ran until then.
    private static List<string> Early(ProcessMaps maps, nint program, nint library)
    {
        List<string> early = [];
        for (var one = program; one != 0; one = Following(one))
        {
            var name = maps.NameAtAddress(TableAt(one));
            if (name.StartsWith('/') && !early.Contains(name)) early.Add(name);
            if (one == library) break;
        }

        return early;
    }

    // The runtime maps the file of the program as one piece. Memory that takes the place of a part of it splits that.
    private static ulong Split(ProcessMaps maps)
    {
        if (!typeof(CompilerWatch).Assembly.TryGetRawMetadata(out var metadata, out _)) return 1;

        var piece = maps.Find((long)metadata);
        if (piece < 0 || maps.OffsetOf(piece) != 0 || !ProcessMaps.IsOnDisk(maps.NameOf(piece))) return 1;
        if (maps.IsGone(piece)) return 0;

        try
        {
            using var file = File.OpenHandle(maps.NameOf(piece));

            return RandomAccess.GetLength(file) > maps.EndOf(piece) - maps.StartOf(piece) ? 1UL : 0;
        }
        catch (IOException)
        {
            return 0;
        }
        catch (UnauthorizedAccessException)
        {
            return 0;
        }
    }

    // Nothing writes to the code of a library or the framework. A written page of a file becomes private to the process
    // and the kernel reports it.
    private static ulong Written(ProcessMaps maps, List<string> early)
    {
        var found = 0UL;
        try
        {
            using var pages = File.OpenHandle(Pages);
            for (var piece = 0; piece < maps.Count; piece++)
            {
                var name = maps.NameOf(piece);
                if (!maps.Allows(piece, 'x') || (name != VirtualLibrary && !ProcessMaps.IsOnDisk(name))) continue;
                if (HasOwnPage(pages, maps.StartOf(piece), maps.EndOf(piece))) found++;
            }
        }
        catch (IOException)
        {
            foreach (var path in early) found += Changed(maps, path);
        }
        catch (UnauthorizedAccessException)
        {
            foreach (var path in early) found += Changed(maps, path);
        }

        return found;
    }

    private static bool HasOwnPage(SafeFileHandle pages, long start, long end)
    {
        var size = Environment.SystemPageSize;
        var held = new ulong[(end - start) / size];
        var read = RandomAccess.Read(pages, MemoryMarshal.AsBytes(held.AsSpan()), start / size * sizeof(ulong));
        for (var page = 0; page < read / sizeof(ulong); page++)
            if ((held[page] & (Present | Swapped)) != 0 && (held[page] & FromFile) == 0)
                return true;

        return false;
    }

    // This compares the code with the file where the kernel does not report written pages. The rest of the last page
    // comes from the file too.
    private static ulong Changed(ProcessMaps maps, string path)
    {
        try
        {
            var first = maps.FindFile(path);
            if (first < 0 || maps.IsGone(first)) return 0;

            using var opened = File.OpenHandle(path);
            var file = new LibraryFile(opened, 0);
            for (var piece = first; piece < maps.Count; piece++)
            {
                if (maps.NameOf(piece) != path || !maps.Allows(piece, 'x') || !maps.Allows(piece, 'r')) continue;

                var start = maps.StartOf(piece);
                for (var at = start; at < maps.EndOf(piece); at += Block)
                {
                    var length = (int)Math.Min(Block, maps.EndOf(piece) - at);
                    var held = file.Read(maps.OffsetOf(piece) + at - start, length);
                    if (!new ReadOnlySpan<byte>((void*)at, held.Length).SequenceEqual(held)) return 1;
                }
            }
        }
        catch (IOException)
        {
            return 0;
        }
        catch (UnauthorizedAccessException)
        {
            return 0;
        }

        return 0;
    }

    // Marks the pieces of memory that belong to an early library or the kernel's own library.
    private static bool[] Leads(ProcessMaps maps, List<string> early)
    {
        var leads = new bool[maps.Count];
        for (var piece = 0; piece < maps.Count; piece++)
        {
            var name = maps.OwnerOf(maps.StartOf(piece));
            leads[piece] = name == VirtualLibrary || early.Contains(name);
        }

        return leads;
    }

    // The loader fills in the pointers of a library and then makes them read only. Each must point where the file says
    // or into the library itself, an early library or the kernel's library.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static ulong Turned(ProcessMaps maps, string path, bool[] allowed)
    {
        const int Entry = 24;
        const int Own = 8;
        const int Pointer = 1;
        const int Data = 6;
        const int Code = 7;
        const int Chosen = 37;
        try
        {
            var first = maps.FindFile(path);
            if (maps.IsGone(first)) return 0;

            using var opened = File.OpenHandle(path);
            var file = new LibraryFile(opened, 0);
            var part = file.FindSealed();
            if (part < 0) return 0;

            var start = maps.StartOf(first);
            var from = file.StartOf(part);
            var to = from + file.SizeOf(part);
            foreach (var table in file.Relocations())
            {
                for (var at = 0; at + Entry <= table.Length; at += Entry)
                {
                    var place = BitConverter.ToInt64(table, at);
                    if (place < from || place >= to) continue;

                    var kind = BitConverter.ToInt32(table, at + 8);
                    var held = *(long*)(start + place);
                    if (kind == Own && held != start + BitConverter.ToInt64(table, at + 16)) return 1;
                    if (kind is not (Pointer or Data or Code or Chosen) || held == 0) continue;

                    var piece = maps.Find(held);
                    if (piece < 0 || !allowed[piece]) return 1;
                }
            }
        }
        catch (IOException)
        {
            return 0;
        }
        catch (UnauthorizedAccessException)
        {
            return 0;
        }

        return 0;
    }

    private static List<(long Start, long End)> ListSegments(ProcessMaps maps, ProcessMemory memory, int library)
    {
        // The first segment is the start of the file and lists the other segments.
        var start = maps.StartOf(library);
        var file = new LibraryFile(memory.Handle, start);
        List<(long Start, long End)> written = [];
        for (var segment = 0; segment < file.Count; segment++)
            if (file.IsWritten(segment))
                written.Add((start + file.StartOf(segment), start + file.StartOf(segment) + file.SizeOf(segment)));

        return written;
    }

    private static bool IsAmong(string path, string[] files)
    {
        foreach (var file in files)
            if (Path.GetFileName(file) == Path.GetFileName(path))
                return true;

        return false;
    }

    // An entry of the loader's list is the object's address, name, dynamic table and next entry.
    private static nint Following(nint entry)
    {
        return *(nint*)(entry + 3 * sizeof(long));
    }

    private static nint TableAt(nint entry)
    {
        return *(nint*)(entry + 2 * sizeof(long));
    }

    private static string NameOf(nint entry)
    {
        return Marshal.PtrToStringUTF8(*(nint*)(entry + sizeof(long))) ?? string.Empty;
    }

    private static bool IsListed(nint program, string name)
    {
        for (var one = Following(program); one != 0; one = Following(one))
            if (Path.GetFileName(NameOf(one)) == name)
                return true;

        return false;
    }

    // Returns the names of the needed libraries in the program's order.
    private static List<string> NeededBy(nint program)
    {
        const long Last = 0;
        const long Needed = 1;
        const long Texts = 5;
        var dynamic = *(long**)(program + 2 * sizeof(long));
        List<long> places = [];
        long texts = 0;
        for (var at = dynamic; at[0] != Last; at += 2)
        {
            if (at[0] == Needed) places.Add(at[1]);
            if (at[0] == Texts) texts = at[1];
        }

        List<string> names = [];
        if (texts == 0) return names;

        // The loader may have added where the program lies already.
        var moved = *(long*)program;
        if (texts < moved) texts += moved;

        foreach (var place in places) names.Add(Marshal.PtrToStringUTF8((nint)(texts + place)) ?? string.Empty);

        return names;
    }
}
