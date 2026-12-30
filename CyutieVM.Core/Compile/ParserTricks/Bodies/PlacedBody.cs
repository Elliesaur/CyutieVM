using AsmResolver;
using AsmResolver.IO;

namespace CyutieVM.Core.Compile.ParserTricks.Bodies;

/// <summary>
///     A reference to a body that another method places. The image builder would place a bounded one again.
/// </summary>
internal sealed class PlacedBody : ISegmentReference
{
    private readonly ISegment _segment;

    public PlacedBody(ISegment segment)
    {
        _segment = segment;
    }

    public ulong Offset => _segment.Offset;

    public uint Rva => _segment.Rva;

    public bool CanRead => false;

    public bool IsBounded => false;

    public BinaryStreamReader CreateReader()
    {
        throw new InvalidOperationException("A shared body is read through the method that places it.");
    }

    public ISegment GetSegment()
    {
        return _segment;
    }
}
