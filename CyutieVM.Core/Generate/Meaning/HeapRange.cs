namespace CyutieVM.Core.Generate.Meaning;

/// <summary>Describes where a program's heap starts and ends and where both are stored.</summary>
internal sealed class HeapRange
{
    public HeapRange(long cursorAt, long cursor, long limitAt, long limit)
    {
        if (cursorAt < 0)
            throw new ArgumentOutOfRangeException(
                nameof(cursorAt), cursorAt, "A position is counted from nothing.");

        if (limitAt < 0)
            throw new ArgumentOutOfRangeException(
                nameof(limitAt), limitAt, "A position is counted from nothing.");

        if (cursor >= limit)
            throw new ArgumentOutOfRangeException(
                nameof(cursor), cursor, $"A heap opening at {cursor} holds nothing below {limit}.");

        CursorAt = cursorAt;
        Cursor = cursor;
        LimitAt = limitAt;
        Limit = limit;
    }

    /// <summary>Gets the position that stores the next cell an allocation takes.</summary>
    public long CursorAt { get; }

    /// <summary>Gets the first cell an allocation may take.</summary>
    public long Cursor { get; }

    public long LimitAt { get; }

    /// <summary>Gets the first cell no allocation may pass. The text begins there.</summary>
    public long Limit { get; }
}
