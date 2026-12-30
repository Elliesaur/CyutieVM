using System.Globalization;
using System.Text;
using CyutieVM.Core.Generate.Emit;

namespace CyutieVM.Core.Generate.Providers.Program;

/// <summary>The number that refers to each kind of operation in the records of one build.</summary>
internal sealed class KindNumbering
{
    private const char WithheldMark = 'w';

    private readonly long[] _numbers;
    private readonly bool[] _withheld;

    private KindNumbering(long[] numbers, bool[] withheld)
    {
        _numbers = numbers;
        _withheld = withheld;
    }

    /// <summary>Chooses a numbering with the withheld kinds last and returns it as text.</summary>
    public static string Draw(WordStream words, int kinds, IReadOnlySet<int> withheld)
    {
        List<int> carried = [];
        for (var kind = 0; kind < kinds; kind++)
            if (!withheld.Contains(kind))
                carried.Add(kind);

        for (var at = carried.Count - 1; at > 0; at--)
        {
            var other = (int)(words.Next() % (ulong)(at + 1));
            (carried[at], carried[other]) = (carried[other], carried[at]);
        }

        var numbers = new long[kinds];
        for (var at = 0; at < carried.Count; at++) numbers[carried[at]] = at;

        var next = carried.Count;
        for (var kind = 0; kind < kinds; kind++)
            if (withheld.Contains(kind))
                numbers[kind] = next++;

        StringBuilder spelled = new();
        for (var kind = 0; kind < kinds; kind++)
        {
            if (kind > 0) spelled.Append(',');

            spelled.Append(numbers[kind].ToString(CultureInfo.InvariantCulture));
            if (withheld.Contains(kind)) spelled.Append(WithheldMark);
        }

        return spelled.ToString();
    }

    public static KindNumbering Read(string spelled)
    {
        var parts = spelled.Split(',');
        var numbers = new long[parts.Length];
        var withheld = new bool[parts.Length];
        for (var at = 0; at < parts.Length; at++)
        {
            var part = parts[at];
            if (part.EndsWith(WithheldMark))
            {
                withheld[at] = true;
                part = part[..^1];
            }

            numbers[at] = long.Parse(part, CultureInfo.InvariantCulture);
        }

        return new KindNumbering(numbers, withheld);
    }

    public long Number(long kind)
    {
        return kind >= 0 && kind < _numbers.Length
            ? _numbers[kind]
            : throw new EmissionException(
                $"This encoding numbers {_numbers.Length} kinds and a program uses kind {kind}.");
    }

    /// <summary>Determines whether a kind is one that the operation set of the build may not contain.</summary>
    public bool Withholds(long kind)
    {
        return kind >= 0 && kind < _withheld.Length && _withheld[kind];
    }
}
