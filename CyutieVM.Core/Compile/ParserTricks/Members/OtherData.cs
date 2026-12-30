using AsmResolver;
using AsmResolver.IO;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>A reference to data that another row brings into the image.</summary>
internal sealed class OtherData : ISegmentReference
{
    private readonly ISegmentReference _data;

    public OtherData(ISegmentReference data)
    {
        _data = data;
    }

    public ulong Offset => _data.Offset;

    public uint Rva => _data.Rva;

    public bool CanRead => false;

    public bool IsBounded => false;

    public BinaryStreamReader CreateReader()
    {
        throw new InvalidOperationException("The data belongs to another row.");
    }

    public ISegment? GetSegment()
    {
        return null;
    }
}
