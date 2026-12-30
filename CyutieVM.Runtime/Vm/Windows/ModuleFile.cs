using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CyutieVM.Core.Vm;

/// <summary>Represents the file of a Windows library and what the loader makes of it.</summary>
public sealed unsafe class ModuleFile
{
    /// <summary>The byte sizes of the headers and of one section header.</summary>
    private const int HeaderSize = 1 << 12;
    private const int SectionSize = 40;

    /// <summary>Byte offsets of the header fields that are read.</summary>
    private const int RealAt = 0x3C;
    private const int CountAt = 6;
    private const int OptionalSizeAt = 20;
    private const int OptionalAt = 24;
    private const int BaseAt = 48;
    private const int TablesAt = 136;

    /// <summary>
    ///     Byte offsets in a section header of its memory size and address, its file size and offset and its kind.
    /// </summary>
    private const int SizeAt = 8;
    private const int PlaceAt = 12;
    private const int FileSizeAt = 16;
    private const int FilePlaceAt = 20;
    private const int KindAt = 36;

    /// <summary>Indexes of the header's data tables. Each entry is eight bytes.</summary>
    private const int Imports = 1;
    private const int LateImports = 13;
    private const int Managed = 14;

    /// <summary>
    ///     The size of an import entry and the offsets of its name list and address list. A delay loaded library's
    ///     entry is longer.
    /// </summary>
    private const int ImportSize = 20;
    private const int ImportNamesAt = 0;
    private const int ImportPlacesAt = 16;
    private const int LateSize = 32;
    private const int LateNamesAt = 16;
    private const int LatePlacesAt = 12;

    /// <summary>The section flag for executable code.</summary>
    private const uint Runs = 0x20000000;

    /// <summary>The magic number that starts the header of a 64 bit library.</summary>
    private const int Wide = 0x20B;

    private const int Block = 1 << 16;

    private readonly SafeFileHandle _file;
    private readonly byte[] _header;
    private readonly int _real;
    private readonly int _sections;

    /// <summary>Reads what the file of a library says about its sections.</summary>
    /// <param name="file">The file.</param>
    public ModuleFile(SafeFileHandle file)
    {
        _file = file;
        _header = Read(0, (int)Math.Min(HeaderSize, RandomAccess.GetLength(file)));
        _real = BitConverter.ToInt32(_header, RealAt);
        _sections = _real + OptionalAt + BitConverter.ToUInt16(_header, _real + OptionalSizeAt);
    }

    /// <summary>
    ///     Gets whether the library has code for this processor. An assembly that was not compiled ahead has none.
    /// </summary>
    public bool HasCode => BitConverter.ToUInt16(_header, _real + OptionalAt) == Wide;

    /// <summary>
    ///     Gets whether the library is an assembly. The runtime fills in its imports and the loader does not.
    /// </summary>
    public bool IsManaged => TableAt(Managed) != 0;

    private int Count => BitConverter.ToUInt16(_header, _real + CountAt);

    /// <summary>
    ///     Determines whether the code of the library is in memory as the loader put it there.
    /// </summary>
    /// <param name="start">Where the library starts in memory.</param>
    public bool HasCodeAt(long start)
    {
        var moved = start - BitConverter.ToInt64(_header, _real + BaseAt);
        var block = new byte[Block];
        for (var section = 0; section < Count; section++)
        {
            if ((BitConverter.ToUInt32(_header, FieldOf(section, KindAt)) & Runs) == 0) continue;

            var place = start + BitConverter.ToInt32(_header, FieldOf(section, PlaceAt));
            var offset = BitConverter.ToInt32(_header, FieldOf(section, FilePlaceAt));
            var size = Math.Min(
                BitConverter.ToInt32(_header, FieldOf(section, SizeAt)),
                BitConverter.ToInt32(_header, FieldOf(section, FileSizeAt)));

            for (var at = 0; at < size;)
            {
                var held = Read(offset + at, block.AsSpan(0, Math.Min(Block, size - at)));
                var same = CountSame(held, new ReadOnlySpan<byte>((void*)(place + at), held.Length), moved);
                if (same < 0 || (same < held.Length && at + held.Length == size)) return false;

                at += same;
            }
        }

        return true;
    }

    /// <summary>Lists the offsets from the start of the library of the addresses that the loader fills in.</summary>
    public List<int> ListImports()
    {
        List<int> places = [];
        Collect(places, Imports, ImportSize, ImportNamesAt, ImportPlacesAt);
        Collect(places, LateImports, LateSize, LateNamesAt, LatePlacesAt);

        return places;
    }

    // Code differs from the file only in addresses and each by the distance the library was moved. Returns how many
    // bytes match or a negative number. An address that continues in the next block is not counted yet.
    private static int CountSame(ReadOnlySpan<byte> file, ReadOnlySpan<byte> memory, long moved)
    {
        for (var at = 0; at < file.Length;)
        {
            at += file.Slice(at).CommonPrefixLength(memory.Slice(at));
            if (at == file.Length) break;

            var end = EndOfAddress(file, memory, at, moved);
            if (end == 0) return at > file.Length - sizeof(long) ? at - sizeof(long) + 1 : -1;

            at = end;
        }

        return file.Length;
    }

    private static int EndOfAddress(ReadOnlySpan<byte> file, ReadOnlySpan<byte> memory, int at, long moved)
    {
        var last = Math.Min(at, file.Length - sizeof(long));
        for (var start = Math.Max(at - sizeof(long) + 1, 0); start <= last; start++)
            if (MemoryMarshal.Read<long>(memory.Slice(start)) - MemoryMarshal.Read<long>(file.Slice(start)) == moved)
                return start + sizeof(long);

        return 0;
    }

    private void Collect(List<int> places, int table, int size, int namesAt, int placesAt)
    {
        for (var entry = TableAt(table); entry != 0; entry += size)
        {
            var told = Read(OffsetOf(entry), size);
            var names = BitConverter.ToInt32(told, namesAt);
            var place = BitConverter.ToInt32(told, placesAt);
            if (place == 0) break;

            // The name list ends with an empty entry and there is one address for each name.
            if (names == 0) names = place;
            while (BitConverter.ToInt64(Read(OffsetOf(names), sizeof(long)), 0) != 0)
            {
                places.Add(place);
                names += sizeof(long);
                place += sizeof(long);
            }
        }
    }

    private int TableAt(int table)
    {
        return BitConverter.ToInt32(_header, _real + TablesAt + table * sizeof(long));
    }

    private int FieldOf(int section, int field)
    {
        return _sections + section * SectionSize + field;
    }

    // Converts a memory offset into a file offset.
    private int OffsetOf(int place)
    {
        for (var section = 0; section < Count; section++)
        {
            var start = BitConverter.ToInt32(_header, FieldOf(section, PlaceAt));
            if (place >= start && place < start + BitConverter.ToInt32(_header, FieldOf(section, FileSizeAt)))
                return place - start + BitConverter.ToInt32(_header, FieldOf(section, FilePlaceAt));
        }

        throw new IOException();
    }

    private byte[] Read(long offset, int length)
    {
        var held = new byte[length];
        Read(offset, held.AsSpan());

        return held;
    }

    private Span<byte> Read(long offset, Span<byte> into)
    {
        return RandomAccess.Read(_file, into, offset) == into.Length ? into : throw new IOException();
    }
}
