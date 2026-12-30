using AsmResolver.DotNet;
using CyutieVM.Core.Compile;
using CyutieVM.Core.Compile.Fallbacks;

namespace CyutieVM.Reports;

internal sealed class MeasureReport
{
    private const int NamesPerReason = 4;
    private const int FlagReadLimit = 8;

    public required ProtectedProgram Program { get; init; }

    public required string Input { get; init; }

    /// <summary>Maps each input method with a body to its namespace.</summary>
    public required IReadOnlyDictionary<MethodDefinition, string> Namespaces { get; init; }

    public required int ReasonLimit { get; init; }

    public required IReadOnlyList<string> ExplainedMethods { get; init; }

    public void Write(TextWriter writer)
    {
        WriteTotals(writer);
        writer.WriteLine();
        WriteReasons(writer);
        writer.WriteLine();
        WriteNamespaces(writer);
        if (ExplainedMethods.Count > 0) WriteExplanations(writer);
    }

    private void WriteTotals(TextWriter writer)
    {
        // The methods the build added are not part of the input.
        var refused = Program.Fallbacks.Count - Program.AddedMethods.Count;
        var virtualized = Namespaces.Count - refused;

        writer.WriteLine(Input);
        writer.WriteLine($"  methods with a body : {Namespaces.Count}");
        writer.WriteLine(
            $"  virtualized         : {virtualized} ({100.0 * virtualized / Namespaces.Count:F1} per cent)");
        writer.WriteLine($"  fell back           : {refused}");
        writer.WriteLine($"  blob                : {Program.Bytecode.Length} bytes");

        // A jump reads the wrong flags when the instruction before it is not the one that sets them.
        if (Program.FlagAdjacency.Count == 0) return;

        writer.WriteLine($"  stale flag reads    : {Program.FlagAdjacency.Count}. This is a compiler bug. Please "
            + "report it");
        foreach (var read in Program.FlagAdjacency.Take(FlagReadLimit))
            writer.WriteLine($"                        {read}");
    }

    private void WriteReasons(TextWriter writer)
    {
        var reasons = Program.Fallbacks
            .GroupBy(fallback => FirstReason(fallback.Reason))
            .OrderByDescending(group => group.Count())
            .Take(ReasonLimit);

        foreach (var reason in reasons)
        {
            writer.WriteLine($"{reason.Count(),6}  {reason.Key}");
            foreach (var name in reason.Select(QualifiedName).Order().Take(NamesPerReason))
                writer.WriteLine($"          {name}");
        }
    }

    private void WriteNamespaces(TextWriter writer)
    {
        var refused = Program.Fallbacks
            .GroupBy(fallback => Namespaces.GetValueOrDefault(fallback.Method, "(erased)"))
            .ToDictionary(group => group.Key, group => group.Count());

        writer.WriteLine("  bodies  virtual        namespace");
        foreach (var group in Namespaces.Values.GroupBy(name => name).OrderByDescending(group => group.Count()))
        {
            var bodies = group.Count();
            var virtualized = bodies - refused.GetValueOrDefault(group.Key);
            writer.WriteLine($"{bodies,8}  {virtualized,6} {100.0 * virtualized / bodies,5:F1}%  {group.Key}");
        }
    }

    private void WriteExplanations(TextWriter writer)
    {
        writer.WriteLine();
        foreach (var name in ExplainedMethods)
        {
            var refused = Program.Fallbacks.Where(fallback => fallback.OriginalName == name).ToList();
            writer.WriteLine(refused.Count == 0 ? $"  '{name}' was not refused." : $"  '{name}' was refused:");
            foreach (var fallback in refused)
                writer.WriteLine($"      {QualifiedName(fallback)}: {fallback.Reason}");
        }
    }

    private static string QualifiedName(FallbackMethod fallback)
    {
        var declaring = fallback.Method.DeclaringType?.Name?.ToString();

        return declaring is null ? fallback.OriginalName : $"{declaring}.{fallback.OriginalName}";
    }

    private static string FirstReason(string reason)
    {
        const string second = " The whole-method walker also refused it:";
        var cut = reason.IndexOf(second, StringComparison.Ordinal);

        return cut < 0 ? reason : reason[..cut];
    }
}
