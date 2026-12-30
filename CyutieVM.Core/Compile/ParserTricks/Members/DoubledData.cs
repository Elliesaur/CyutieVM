using AsmResolver;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>
///     Gives each field with data several rows with the right one where the runtime's search ends. A reader that takes
///     the first or the last row reads the data of another field.
/// </summary>
internal sealed class DoubledData : ImageTrick
{
    private const int LeastRows = 3;

    private const int MostRows = 5;

    /// <summary>The number of arrangements tried. The one that misleads for the most fields is used.</summary>
    private const int Tries = 64;

    public override string Name => "doubled-data";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Apply(ImageEditor image)
    {
        var rows = image.Rows<FieldRvaRow>();
        var data = Enumerable.Range(0, rows.Count).Select(at => rows[at]).ToArray();
        if (data.Length < 2) return;

        var fields = Enumerable.Range(0, Tries)
            .Select(_ => data
                .SelectMany(row => Enumerable.Repeat(row.Field, image.Random.Next(LeastRows, MostRows + 1)))
                .ToArray())
            .MaxBy(tried => data.Count(row => IsInside(tried, row.Field)))!;

        // The image writer lays out the data of every row. The other rows stay empty until it has done that.
        rows.Clear();
        foreach (var field in fields) rows.Add(new FieldRvaRow(new DataSegment([]).ToReference(), field));

        var right = data.Select(row => FieldDataRows.Find(rows, row.Field)).ToHashSet();
        foreach (var row in data) rows[FieldDataRows.Find(rows, row.Field)] = row;

        var others = Enumerable.Range(0, rows.Count).Where(at => !right.Contains(at))
            .ToDictionary(at => at, _ => data[image.Random.Next(data.Length)].Data);
        image.AfterLayout(() =>
        {
            foreach (var (at, other) in others) rows[at] = new FieldRvaRow(new OtherData(other), fields[at]);
        });
    }

    private static bool IsInside(uint[] fields, uint field)
    {
        var at = FieldDataRows.Find(fields.Length, position => fields[position], field);

        return at > 0 && at < fields.Length - 1 && fields[at - 1] == field && fields[at + 1] == field;
    }
}
