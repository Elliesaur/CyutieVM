namespace CyutieVM.Core.Generate.Providers.Program;

internal sealed class RecordDecodingInfo
{
    public RecordDecodingInfo(
        long head, long count, ulong factor, ulong offset, ulong space, ulong lanes)
    {
        Head = head;
        Count = count;
        Factor = factor;
        Offset = offset;
        Space = space;
        Lanes = lanes;
    }

    public long Head { get; }

    public long Count { get; }

    public ulong Factor { get; }

    public ulong Offset { get; }

    /// <summary>Gets the widest head in the space. Every head is masked to it.</summary>
    public ulong Space { get; }

    /// <summary>Gets the order of an operand's bytes at three bits per lane.</summary>
    public ulong Lanes { get; }
}
