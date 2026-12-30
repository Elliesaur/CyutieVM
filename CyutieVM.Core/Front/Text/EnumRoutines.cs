namespace CyutieVM.Core.Front.Text;

/// <summary>
///     Parses program enum text as <c>Enum.Parse</c> and <c>Enum.TryParse</c> do. It accepts comma separated member
///     names or a number in the underlying type's range.
/// </summary>
internal static class EnumRoutines
{
    private const int Found = 0;
    private const int Missing = 1;
    private const int Empty = 2;
    private const int Overflow = 3;

    public static long Parse(
        string value, bool ignoreCase, string[] names, string[] folded, long[] values, long minimum, long maximum,
        string overflow)
    {
        if (value is null) throw new ArgumentNullException(nameof(value));

        var parsed = 0L;
        return Read(value, ignoreCase ? folded : names, ignoreCase, values, minimum, maximum, ref parsed) switch
        {
            Found => parsed,
            Empty => throw new ArgumentException(
                "Must specify valid information for parsing in the string.", nameof(value)),
            Overflow => throw new OverflowException(overflow),
            _ => throw new ArgumentException($"Requested value '{value}' was not found.")
        };
    }

    public static bool TryParse(
        string? value, bool ignoreCase, string[] names, string[] folded, long[] values, long minimum, long maximum,
        out long parsed)
    {
        // A failed parse returns zero even after some names were read.
        var read = 0L;
        var table = ignoreCase ? folded : names;
        var found = value is not null && Read(value, table, ignoreCase, values, minimum, maximum, ref read) == Found;
        parsed = found ? read : 0;

        return found;
    }

    // Text starting as a number is only read as one. Ignoring case compares invariant upper case names as an ordinal
    // comparison does.
    private static int Read(
        string value, string[] names, bool folding, long[] values, long minimum, long maximum, ref long parsed)
    {
        var text = value.Trim();
        if (text.Length == 0) return Empty;
        if (text[0] is '-' or '+' or >= '0' and <= '9') return Number(text, minimum, maximum, ref parsed);

        for (var start = 0;;)
        {
            var comma = text.IndexOf(',', start);
            var name = comma < 0 && start == 0
                ? text
                : text.Substring(start, (comma < 0 ? text.Length : comma) - start).Trim();
            var at = Array.IndexOf(names, folding ? name.ToUpperInvariant() : name);
            if (at < 0) return Missing;

            parsed |= values[at];
            if (comma < 0) return Found;

            start = comma + 1;
        }
    }

    private static int Number(string text, long minimum, long maximum, ref long parsed)
    {
        var negative = text[0] == '-';
        var first = text[0] is '-' or '+' ? 1 : 0;
        if (first == text.Length) return Missing;

        // An overflowing magnitude stays just past what a long holds.
        const ulong limit = (ulong)long.MaxValue + 1;
        var magnitude = 0UL;
        for (var at = first; at < text.Length; at++)
        {
            if (text[at] is < '0' or > '9') return Missing;

            magnitude = magnitude > limit / 10 ? limit + 1 : magnitude * 10 + (ulong)(text[at] - '0');
        }

        if (magnitude > (negative ? limit : limit - 1)) return Overflow;

        var number = negative ? unchecked((long)(0UL - magnitude)) : (long)magnitude;
        if (number < minimum || number > maximum) return Overflow;

        parsed = number;
        return Found;
    }
}
