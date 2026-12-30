using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace CyutieVM.Core.Vm;

/// <summary>
///     Digests a range of the assembly through the loaded image or the file. Returns zero if the range cannot be
///     reached.
/// </summary>
public static unsafe class ImageBytes
{
    private const ulong Prime = 0xD6E8FEB86659FD93UL;

    private const int FieldModule = 24;

    private const int AssemblyModule = 16;

    private const uint RvaBits = 0x07FFFFFF;

    private const string Devices = "/dev/";

    /// <summary>Digests the range at the image found through the runtime's record of a data field.</summary>
    /// <param name="offset">The offset of the range in the file.</param>
    /// <param name="count">The length of the range.</param>
    /// <param name="identity">The offset of the module version id in the file.</param>
    /// <param name="slot">The place of the pointer to the image in the runtime's module record.</param>
    /// <param name="seed">What the digest starts as.</param>
    /// <param name="field">A data field of the assembly.</param>
    /// <returns>The digest or zero if the range cannot be reached.</returns>
    public static ulong FieldRecord(
        long offset, long count, long identity, long slot, ulong seed, RuntimeFieldHandle field)
    {
        try
        {
            using var memory = new ProcessMemory();
            var module = Word(memory, Word(memory, field.Value) + FieldModule);
            var rva = (uint)Word(memory, field.Value + IntPtr.Size + sizeof(uint)) & RvaBits;
            var digest = Loaded(memory, Word(memory, module + slot), offset, count, identity, seed);

            return digest == 0 ? 0 : digest ^ Placed(rva);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Digests the range at the image found through the layout the runtime describes.</summary>
    /// <param name="offset">The offset of the range in the file.</param>
    /// <param name="count">The length of the range.</param>
    /// <param name="identity">The offset of the module version id in the file.</param>
    /// <param name="seed">What the digest starts as.</param>
    /// <returns>The digest or zero if the range cannot be reached.</returns>
    public static ulong Descriptor(long offset, long count, long identity, ulong seed)
    {
        try
        {
            using var memory = new ProcessMemory();
            var described = Describe(memory);
            var owner = Entry(described, "\"MethodTable\":{", "\"Module\":");
            var slot = Entry(described, "\"Module\":{", "\"Base\":");
            if (owner < 0 || slot < 0) return 0;

            var module = Word(memory, typeof(ImageBytes).TypeHandle.Value + (nint)owner);

            return Loaded(memory, Word(memory, module + slot), offset, count, identity, seed);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Digests the range at the image found through the private pointer of the reflection module.</summary>
    /// <param name="offset">The offset of the range in the file.</param>
    /// <param name="count">The length of the range.</param>
    /// <param name="identity">The offset of the module version id in the file.</param>
    /// <param name="slot">The place of the pointer to the image in the runtime's module record.</param>
    /// <param name="seed">What the digest starts as.</param>
    /// <returns>The digest or zero if the range cannot be reached.</returns>
    public static ulong ModulePointer(long offset, long count, long identity, long slot, ulong seed)
    {
        try
        {
            using var memory = new ProcessMemory();
            var module = Private(typeof(ImageBytes).Module, "m_pData");

            return Loaded(memory, Word(memory, module + slot), offset, count, identity, seed);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Digests the range at the image found through the private pointer of the reflection assembly.</summary>
    /// <param name="offset">The offset of the range in the file.</param>
    /// <param name="count">The length of the range.</param>
    /// <param name="identity">The offset of the module version id in the file.</param>
    /// <param name="slot">The place of the pointer to the image in the runtime's module record.</param>
    /// <param name="seed">What the digest starts as.</param>
    /// <returns>The digest or zero if the range cannot be reached.</returns>
    public static ulong AssemblyPointer(long offset, long count, long identity, long slot, ulong seed)
    {
        try
        {
            using var memory = new ProcessMemory();
            var module = Word(memory, Private(typeof(ImageBytes).Assembly, "m_assembly") + AssemblyModule);

            return Loaded(memory, Word(memory, module + slot), offset, count, identity, seed);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Digests the range at the image found among the mappings of the process.</summary>
    /// <param name="offset">The offset of the range in the file.</param>
    /// <param name="count">The length of the range.</param>
    /// <param name="identity">The offset of the module version id in the file.</param>
    /// <param name="seed">What the digest starts as.</param>
    /// <returns>The digest or zero if the range cannot be reached.</returns>
    public static ulong Mappings(long offset, long count, long identity, ulong seed)
    {
        try
        {
            using var memory = new ProcessMemory();

            return Loaded(memory, FindMapped(memory, identity), offset, count, identity, seed);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Digests the range as the system reads it out of the memory of the process.</summary>
    /// <param name="offset">The offset of the range in the file.</param>
    /// <param name="count">The length of the range.</param>
    /// <param name="identity">The offset of the module version id in the file.</param>
    /// <param name="seed">What the digest starts as.</param>
    /// <returns>The digest or zero if the range cannot be reached.</returns>
    public static ulong ProcessMemory(long offset, long count, long identity, ulong seed)
    {
        try
        {
            using var memory = new ProcessMemory();
            var place = FindPlace(memory, FindMapped(memory, identity), offset, identity);
            var bytes = new byte[(int)count];

            return place != 0 && Peek(memory, place, bytes) ? Fold(bytes, seed) : 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Digests the range of the file at the location of the assembly.</summary>
    /// <param name="offset">The offset of the range in the file.</param>
    /// <param name="count">The length of the range.</param>
    /// <param name="identity">The offset of the module version id in the file.</param>
    /// <param name="seed">What the digest starts as.</param>
    /// <returns>The digest or zero if the range cannot be reached.</returns>
    public static ulong Location(long offset, long count, long identity, ulong seed)
    {
        try
        {
            return First([typeof(ImageBytes).Assembly.Location], offset, count, identity, seed);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Digests the range of the file at the qualified name of the module.</summary>
    /// <param name="offset">The offset of the range in the file.</param>
    /// <param name="count">The length of the range.</param>
    /// <param name="identity">The offset of the module version id in the file.</param>
    /// <param name="seed">What the digest starts as.</param>
    /// <returns>The digest or zero if the range cannot be reached.</returns>
    public static ulong QualifiedName(long offset, long count, long identity, ulong seed)
    {
        try
        {
            return First([typeof(ImageBytes).Module.FullyQualifiedName], offset, count, identity, seed);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Digests the range of the file among the assemblies the host lists.</summary>
    /// <param name="offset">The offset of the range in the file.</param>
    /// <param name="count">The length of the range.</param>
    /// <param name="identity">The offset of the module version id in the file.</param>
    /// <param name="seed">What the digest starts as.</param>
    /// <returns>The digest or zero if the range cannot be reached.</returns>
    public static ulong ListedAssemblies(long offset, long count, long identity, ulong seed)
    {
        try
        {
            return First(Listed(), offset, count, identity, seed);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Digests the range of the file among those the process holds open.</summary>
    /// <param name="offset">The offset of the range in the file.</param>
    /// <param name="count">The length of the range.</param>
    /// <param name="identity">The offset of the module version id in the file.</param>
    /// <param name="seed">What the digest starts as.</param>
    /// <returns>The digest or zero if the range cannot be reached.</returns>
    public static ulong OpenFiles(long offset, long count, long identity, ulong seed)
    {
        try
        {
            return First(OpenPaths(), offset, count, identity, seed);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>
    ///     Digests the name the host is asked for in its bundle. A bundled copy of another content changes the digest.
    /// </summary>
    /// <param name="offset">The offset of the range in the file.</param>
    /// <param name="count">The length of the range.</param>
    /// <param name="expected">The digest the bundled range has to have.</param>
    /// <param name="seed">What the digest starts as.</param>
    /// <returns>The digest or zero if the range cannot be reached.</returns>
    public static ulong BundleProbe(long offset, long count, long expected, ulong seed)
    {
        try
        {
            var name = typeof(ImageBytes).Module.ScopeName;
            var digest = Fold(Encoding.UTF8.GetBytes(name), seed);
            var within = Bundled(name);
            var program = Environment.ProcessPath;
            if (within <= 0 || program is null) return digest;

            var bytes = new byte[(int)count];
            using var file = File.OpenHandle(program);

            return RandomAccess.Read(file, bytes, within + offset) == bytes.Length
                ? digest ^ Fold(bytes, seed) ^ unchecked((ulong)expected)
                : 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Returns the digest of a run of bytes.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <param name="seed">What the digest starts as.</param>
    /// <returns>The digest.</returns>
    public static ulong Fold(ReadOnlySpan<byte> bytes, ulong seed)
    {
        var hash = seed;
        var at = 0;
        for (; at + sizeof(ulong) <= bytes.Length; at += sizeof(ulong))
            hash = Mix(hash, BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(at)));

        for (; at < bytes.Length; at++) hash = Mix(hash, bytes[at]);

        return hash;
    }

    /// <summary>Returns a digest with one more value in it.</summary>
    /// <param name="hash">The digest.</param>
    /// <param name="value">The value.</param>
    /// <returns>The digest.</returns>
    public static ulong Mix(ulong hash, ulong value)
    {
        hash = unchecked((hash ^ value) * Prime);

        return hash ^ (hash >> 29);
    }

    /// <summary>Returns what the digest of a data field reading is changed by.</summary>
    /// <param name="rva">The address of the data in the image.</param>
    /// <returns>The value the digest is changed by.</returns>
    public static ulong Placed(uint rva)
    {
        return unchecked(rva * Prime);
    }

    private static byte[] Version()
    {
        return typeof(ImageBytes).Module.ModuleVersionId.ToByteArray();
    }

    // Reading the last byte first keeps a range that extends past the image from faulting.
    private static ulong Loaded(
        ProcessMemory memory, long image, long offset, long count, long identity, ulong seed)
    {
        Span<byte> last = stackalloc byte[1];
        var place = FindPlace(memory, image, offset, identity);

        return place != 0 && Peek(memory, place + count - 1, last)
            ? Fold(new ReadOnlySpan<byte>((void*)(nint)place, (int)count), seed)
            : 0;
    }

    private static long FindMapped(ProcessMemory memory, long identity)
    {
        var maps = new ProcessMaps();
        var bundled = Bundled(typeof(ImageBytes).Module.ScopeName);
        for (var piece = 0; piece < maps.Count; piece++)
        {
            var name = maps.NameOf(piece);
            if (!ProcessMaps.IsOnDisk(name) || name.StartsWith(Devices, StringComparison.Ordinal)) continue;

            var image = maps.StartOf(piece) - maps.OffsetOf(piece);
            if (FindPlace(memory, image, 0, identity) != 0) return image;

            // A bundled assembly lies inside the mapped program.
            if (bundled > 0 && FindPlace(memory, image + bundled, 0, identity) != 0) return image + bundled;
        }

        return 0;
    }

    // Returns zero if the image is not this assembly. The Windows loader places each section at a different offset than
    // it has in the file.
    private static long FindPlace(ProcessMemory memory, long image, long offset, long identity)
    {
        Span<byte> magic = stackalloc byte[2];
        if (!Peek(memory, image, magic) || magic[0] != 'M' || magic[1] != 'Z') return 0;
        if (HasVersion(memory, image + identity)) return image + offset;
        if (!OperatingSystem.IsWindows()) return 0;

        return HasVersion(memory, image + PlaceOf(memory, image, identity))
            ? image + PlaceOf(memory, image, offset)
            : 0;
    }

    private static bool HasVersion(ProcessMemory memory, long address)
    {
        Span<byte> found = stackalloc byte[16];

        return Peek(memory, address, found) && found.SequenceEqual(Version());
    }

    private static long PlaceOf(ProcessMemory memory, long image, long offset)
    {
        const int HeaderAt = 0x3C;
        const int SectionSize = 40;
        var header = image + (uint)Word(memory, image + HeaderAt);
        var section = header + 24 + (ushort)Word(memory, header + 20);
        for (var left = (ushort)Word(memory, header + 6); left > 0; left--)
        {
            // The section's memory address, file size and file offset.
            var place = (uint)Word(memory, section + 12);
            var size = (uint)Word(memory, section + 16);
            var start = (uint)Word(memory, section + 20);
            if (offset >= start && offset < start + size) return offset - start + place;

            section += SectionSize;
        }

        return offset;
    }

    private static bool Peek(ProcessMemory memory, long address, Span<byte> into)
    {
        if (address <= ushort.MaxValue) return false;

        try
        {
            return memory.Read(into, address) == into.Length;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static long Word(ProcessMemory memory, long address)
    {
        Span<byte> bytes = stackalloc byte[sizeof(long)];
        if (!Peek(memory, address, bytes)) return 0;

        long word = 0;
        for (var one = 0; one < sizeof(long); one++) word |= (long)bytes[one] << (one * 8);

        return word;
    }

    private static long Private(object holder, string name)
    {
        var field = holder.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);

        return field?.GetValue(holder) is nint pointer ? pointer : 0;
    }

    // The runtime exports a description of its own layout for debuggers to read.
    private static string Describe(ProcessMemory memory)
    {
        var name = OperatingSystem.IsWindows() ? "coreclr.dll" : "libcoreclr.so";
        var path = Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), name);
        if (!NativeLibrary.TryLoad(path, out var library)) library = NativeLibrary.GetMainProgramHandle();
        if (!NativeLibrary.TryGetExport(library, "DotNetRuntimeContractDescriptor", out var contract)) return "";

        var size = (int)(uint)Word(memory, contract + 12);
        var text = (nint)Word(memory, contract + 16);

        return Marshal.PtrToStringUTF8(text, size);
    }

    private static int Entry(string described, string type, string member)
    {
        var at = described.IndexOf(type, StringComparison.Ordinal);
        if (at < 0) return -1;

        at = described.IndexOf(member, at + type.Length, StringComparison.Ordinal);
        if (at < 0) return -1;

        var value = 0;
        var digit = at + member.Length;
        if (digit >= described.Length || !char.IsAsciiDigit(described[digit])) return -1;

        for (; digit < described.Length && char.IsAsciiDigit(described[digit]); digit++)
            value = value * 10 + (described[digit] - '0');

        return value;
    }

    private static ulong First(string[] paths, long offset, long count, long identity, ulong seed)
    {
        var version = Version();
        var bytes = new byte[(int)count];
        foreach (var path in paths)
            if (TryRead(path, offset, identity, version, bytes))
                return Fold(bytes, seed);

        // A bundled assembly has no file of its own. The host says where it lies in the program.
        var within = Bundled(typeof(ImageBytes).Module.ScopeName);

        return within > 0 && Environment.ProcessPath is { } program
                          && TryRead(program, within + offset, within + identity, version, bytes)
            ? Fold(bytes, seed)
            : 0;
    }

    private static string[] Listed()
    {
        var listed = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "";
        var shared = RuntimeEnvironment.GetRuntimeDirectory();
        List<string> own = [];
        foreach (var path in listed.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            if (!path.StartsWith(shared, StringComparison.Ordinal))
                own.Add(path);

        return own.ToArray();
    }

    private static string[] OpenPaths()
    {
        List<string> held = [];
        foreach (var link in Directory.GetFiles("/proc/self/fd"))
            if (new FileInfo(link).LinkTarget is { } target && IsPlainFile(target))
                held.Add(target);

        return held.ToArray();
    }

    // Devices and similar files may block a read or never end.
    private static bool IsPlainFile(string path)
    {
        return path.StartsWith('/') && !path.StartsWith(Devices, StringComparison.Ordinal)
                                    && !path.StartsWith("/proc/", StringComparison.Ordinal);
    }

    private static bool TryRead(string path, long offset, long identity, byte[] version, byte[] into)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length < offset + into.Length) return false;

            using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            Span<byte> found = stackalloc byte[16];

            return RandomAccess.Read(file, found, identity) == found.Length && found.SequenceEqual(version)
                   && RandomAccess.Read(file, into, offset) == into.Length;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static long Bundled(string name)
    {
        if (AppContext.GetData("HOST_RUNTIME_CONTRACT") is not string contract) return 0;

        var table = (nint*)(nint)Convert.ToUInt64(contract, 16);
        var probe = (delegate* unmanaged<byte*, long*, long*, long*, byte>)table[3];
        if (probe == null) return 0;

        var text = Marshal.StringToCoTaskMemUTF8(name);
        try
        {
            long offset = 0, size = 0, compressed = 0;

            return probe((byte*)text, &offset, &size, &compressed) != 0 && compressed == 0 ? offset : 0;
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
        }
    }
}
