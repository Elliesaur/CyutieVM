using Microsoft.Win32.SafeHandles;

namespace CyutieVM.Core.Vm;

/// <summary>Represents the file of a native Linux library and describes how the loader sees it.</summary>
public sealed class LibraryFile
{
    private const int HeaderSize = 64;
    private const int SegmentSize = 56;
    private const int TagSize = 16;

    /// <summary>
    ///     The program header types for loaded memory, the dynamic table and data that becomes read only after loading.
    /// </summary>
    private const int Loaded = 1;
    private const int Dynamic = 2;
    private const int Sealed = 0x6474E552;

    private const int Writable = 2;

    /// <summary>The dynamic tags for the pointer tables and their sizes.</summary>
    private const long Pointers = 7;
    private const long PointersSize = 8;
    private const long Calls = 23;
    private const long CallsSize = 2;

    private readonly SafeFileHandle _file;
    private readonly long _start;
    private readonly byte[] _segments;

    /// <summary>Reads what the file of a library says about its segments.</summary>
    /// <param name="file">The file or the process memory that holds the library.</param>
    /// <param name="start">Where the library starts in it.</param>
    public LibraryFile(SafeFileHandle file, long start)
    {
        _file = file;
        _start = start;
        var header = Read(0, HeaderSize);
        _segments = Read(BitConverter.ToInt64(header, 0x20), BitConverter.ToUInt16(header, 0x38) * SegmentSize);
    }

    /// <summary>Gets how many segments there are.</summary>
    public int Count => _segments.Length / SegmentSize;

    /// <summary>Returns bytes of the file. Fewer are returned where the file ends.</summary>
    public byte[] Read(long offset, int length)
    {
        var held = new byte[length];
        var read = RandomAccess.Read(_file, held, _start + offset);

        return read == length ? held : held.AsSpan(0, Math.Max(read, 0)).ToArray();
    }

    /// <summary>Determines whether a segment is memory that the library writes to.</summary>
    public bool IsWritten(int segment)
    {
        var rights = BitConverter.ToInt32(_segments, segment * SegmentSize + 4);

        return KindOf(segment) == Loaded && (rights & Writable) != 0;
    }

    /// <summary>Returns the start of a segment relative to the library.</summary>
    public long StartOf(int segment)
    {
        return BitConverter.ToInt64(_segments, segment * SegmentSize + 16);
    }

    /// <summary>Returns the bytes a segment has in memory.</summary>
    public long SizeOf(int segment)
    {
        return BitConverter.ToInt64(_segments, segment * SegmentSize + 40);
    }

    /// <summary>Returns the segment that nothing writes to once the library is loaded or a negative number.</summary>
    public int FindSealed()
    {
        for (var segment = 0; segment < Count; segment++)
            if (KindOf(segment) == Sealed)
                return segment;

        return -1;
    }

    /// <summary>Returns the two lists of the pointers the loader fills in. Either may be empty.</summary>
    public byte[][] Relocations()
    {
        return [TableOf(Pointers, PointersSize), TableOf(Calls, CallsSize)];
    }

    private byte[] TableOf(long start, long size)
    {
        long at = 0;
        long length = 0;
        for (var segment = 0; segment < Count; segment++)
        {
            if (KindOf(segment) != Dynamic) continue;

            var tags = Read(OffsetOf(StartOf(segment)), (int)SizeOf(segment));
            for (var tag = 0; tag + TagSize <= tags.Length; tag += TagSize)
            {
                if (BitConverter.ToInt64(tags, tag) == start) at = BitConverter.ToInt64(tags, tag + 8);
                if (BitConverter.ToInt64(tags, tag) == size) length = BitConverter.ToInt64(tags, tag + 8);
            }
        }

        return at == 0 ? [] : Read(OffsetOf(at), (int)length);
    }

    private int KindOf(int segment)
    {
        return BitConverter.ToInt32(_segments, segment * SegmentSize);
    }

    private long OffsetOf(long place)
    {
        for (var segment = 0; segment < Count; segment++)
            if (KindOf(segment) == Loaded && place >= StartOf(segment) && place < StartOf(segment) + SizeOf(segment))
                return place - StartOf(segment) + BitConverter.ToInt64(_segments, segment * SegmentSize + 8);

        return 0;
    }
}
