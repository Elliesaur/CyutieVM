namespace CyutieVM.Core.Front.Cil;

/// <summary>The instructions from one offset to another with both included.</summary>
internal readonly record struct OffsetRange(int From, int To)
{
    public bool Contains(int offset)
    {
        return offset >= From && offset <= To;
    }
}
