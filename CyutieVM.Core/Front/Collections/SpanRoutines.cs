namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Replaces framework members that make a span over an array or string or that format into one. A string's span
///     views a copy of its characters.
/// </summary>
// Each routine is cloned alone and must not call another.
internal static class SpanRoutines
{
    public static Span<T> AsSpan<T>(T[]? array)
    {
        return new Span<T>(array);
    }

    public static Span<T> AsSpan<T>(T[]? array, int start)
    {
        if (array is null)
        {
            if (start != 0) throw new ArgumentOutOfRangeException();

            return default;
        }

        if ((uint)start > (uint)array.Length) throw new ArgumentOutOfRangeException();

        return new Span<T>(array, start, array.Length - start);
    }

    public static Span<T> AsSpan<T>(T[]? array, int start, int length)
    {
        return new Span<T>(array, start, length);
    }

    public static ReadOnlySpan<char> AsSpan(string? text)
    {
        if (text is null) return default;

        var characters = new char[text.Length];
        text.CopyTo(0, characters, 0, text.Length);

        return new ReadOnlySpan<char>(characters);
    }

    public static ReadOnlySpan<char> AsSpan(string? text, int start)
    {
        if (text is null)
        {
            if (start != 0) throw new ArgumentOutOfRangeException(nameof(start));

            return default;
        }

        if ((uint)start > (uint)text.Length) throw new ArgumentOutOfRangeException(nameof(start));

        var characters = new char[text.Length - start];
        text.CopyTo(start, characters, 0, characters.Length);

        return new ReadOnlySpan<char>(characters);
    }

    public static ReadOnlySpan<char> AsSpan(string? text, int start, int length)
    {
        if (text is null)
        {
            if (start != 0 || length != 0) throw new ArgumentOutOfRangeException(nameof(start));

            return default;
        }

        if ((ulong)(uint)start + (uint)length > (uint)text.Length) throw new ArgumentOutOfRangeException(nameof(start));

        var characters = new char[length];
        text.CopyTo(start, characters, 0, length);

        return new ReadOnlySpan<char>(characters);
    }

    public static ReadOnlySpan<char> FromText(string? text)
    {
        if (text is null) return default;

        var characters = new char[text.Length];
        text.CopyTo(0, characters, 0, text.Length);

        return new ReadOnlySpan<char>(characters);
    }

    // A value formats into a span with the same format and provider as its text. Nothing is written if the span is too
    // short.
    public static bool TryFormat(
        int value, Span<char> destination, out int written, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        var text = value.ToString(new string(format.ToArray()), provider);
        if (text.Length > destination.Length)
        {
            written = 0;
            return false;
        }

        for (var at = 0; at < text.Length; at++) destination[at] = text[at];

        written = text.Length;
        return true;
    }

    public static bool TryFormat(
        long value, Span<char> destination, out int written, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        var text = value.ToString(new string(format.ToArray()), provider);
        if (text.Length > destination.Length)
        {
            written = 0;
            return false;
        }

        for (var at = 0; at < text.Length; at++) destination[at] = text[at];

        written = text.Length;
        return true;
    }

    // A span of characters reads as its text.
    public static string Text(ReadOnlySpan<char> span)
    {
        return new string(span.ToArray());
    }

    public static string Text(Span<char> span)
    {
        return new string(span.ToArray());
    }

    public static ReadOnlySpan<char> Trim(ReadOnlySpan<char> span)
    {
        var start = 0;
        while (start < span.Length && char.IsWhiteSpace(span[start])) start++;

        var end = span.Length - 1;
        while (end >= start && char.IsWhiteSpace(span[end])) end--;

        return span.Slice(start, end - start + 1);
    }

    public static ReadOnlySpan<char> TrimStart(ReadOnlySpan<char> span)
    {
        var start = 0;
        while (start < span.Length && char.IsWhiteSpace(span[start])) start++;

        return span.Slice(start);
    }

    public static ReadOnlySpan<char> TrimEnd(ReadOnlySpan<char> span)
    {
        var end = span.Length - 1;
        while (end >= 0 && char.IsWhiteSpace(span[end])) end--;

        return span.Slice(0, end + 1);
    }
}
