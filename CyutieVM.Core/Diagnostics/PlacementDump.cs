using System.Globalization;
using System.Text;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Diagnostics;

/// <summary>Renders where the chosen Store form placed every value.</summary>
internal static class PlacementDump
{
    internal static void Write(
        string path, IReadOnlyList<MeaningProgram> programs, ProgramDriveTally drive)
    {
        var text = new StringBuilder();
        var shared = 0;
        var overlapping = 0;
        var values = 0;
        var body = new StringBuilder();
        foreach (var program in programs)
        {
            if (!drive.Placements.TryGetValue(program.Id, out var placed)) continue;

            values += placed.Count;
            var sharing = Program(body, program, placed);
            shared += sharing.Shared;
            overlapping += sharing.Overlapping;
        }

        text.Append("placed ").Append(Decimal(values)).Append(" values over ")
            .Append(Decimal(drive.Placements.Count)).Append(" programs, ")
            .Append(Decimal(shared)).Append(" locations holding more than one value, ")
            .Append(Decimal(overlapping))
            .AppendLine(" of those holding values whose spans overlap");
        text.Append(body);

        File.WriteAllText(path, text.ToString());
    }

    private static ShareCount Program(
        StringBuilder text, MeaningProgram program, IReadOnlyList<ValuePlacement> placed)
    {
        var spans = Spans(program);
        Dictionary<string, List<ValuePlacement>> holders = new(StringComparer.Ordinal);
        foreach (var placement in placed)
        {
            var location = PlaceText(placement);
            if (!holders.TryGetValue(location, out var holding)) holders[location] = holding = [];
            holding.Add(placement);
        }

        var shared = 0;
        var overlapping = 0;
        var wrote = false;
        foreach (var (location, holding) in holders.OrderBy(static one => one.Key, StringComparer.Ordinal))
        {
            if (holding.Count < 2) continue;

            shared++;
            var clashes = Overlaps(holding, spans);
            if (clashes) overlapping++;

            if (!wrote)
            {
                Header(text, program, placed);
                wrote = true;
            }

            text.Append("    ").Append(location).Append(clashes ? " clashing" : " apart");
            foreach (var placement in holding.OrderBy(static one => one.Value.Id))
                text.Append(' ').Append(NameOf(placement.Value, spans));

            text.AppendLine();
        }

        if (!wrote) return new ShareCount(shared, overlapping);

        foreach (var placement in placed.OrderBy(static one => one.Value.Id))
            text.Append("      ").Append(NameOf(placement.Value, spans)).Append(" at ")
                .AppendLine(PlaceText(placement));

        return new ShareCount(shared, overlapping);
    }

    private static void Header(StringBuilder text, MeaningProgram program, IReadOnlyList<ValuePlacement> placed)
    {
        text.Append("program ").Append(Decimal(program.Id)).Append(", ")
            .Append(Decimal(placed.Count)).Append(" values over ")
            .Append(Decimal(program.Operations.Count))
            .AppendLine(" operations");
    }

    private static Dictionary<MeaningValue, (int From, int To)> Spans(MeaningProgram program)
    {
        Dictionary<MeaningValue, (int From, int To)> spans = [];
        for (var at = 0; at < program.Operations.Count; at++)
        {
            var operation = program.Operations[at];
            if (operation.Result is { } defined) WidenSpan(spans, defined, at);

            foreach (var operand in operation.Operands) WidenSpan(spans, operand, at);

            foreach (var (_, condition, _) in operation.Control.Successors)
                if (condition is not null)
                    WidenSpan(spans, condition, at);
        }

        return spans;
    }

    private static void WidenSpan(
        Dictionary<MeaningValue, (int From, int To)> spans, MeaningValue value, int at)
    {
        spans[value] = spans.TryGetValue(value, out var already)
            ? (Math.Min(already.From, at), Math.Max(already.To, at))
            : (at, at);
    }

    private static bool Overlaps(
        IReadOnlyList<ValuePlacement> holding, Dictionary<MeaningValue, (int From, int To)> spans)
    {
        for (var one = 0; one < holding.Count; one++)
        for (var other = one + 1; other < holding.Count; other++)
        {
            if (!spans.TryGetValue(holding[one].Value, out var first)) continue;
            if (!spans.TryGetValue(holding[other].Value, out var second)) continue;
            if (first.From <= second.To && second.From <= first.To) return true;
        }

        return false;
    }

    private static string PlaceText(ValuePlacement placement)
    {
        return placement.Where + " " + string.Join(
            ",", placement.At.Select(static word => word.ToString(CultureInfo.InvariantCulture)));
    }

    private static string NameOf(MeaningValue value, Dictionary<MeaningValue, (int From, int To)> spans)
    {
        var kind = value.Type.IsReference ? "ref" : Decimal(value.Type.Bits);
        if (!spans.TryGetValue(value, out var span)) return $"v{Decimal(value.Id)}({kind},nowhere)";

        return $"v{Decimal(value.Id)}({kind},{Decimal(span.From)}-{Decimal(span.To)})";
    }

    private static string Decimal(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }

    private readonly record struct ShareCount(int Shared, int Overlapping);
}
