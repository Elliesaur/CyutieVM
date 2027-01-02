using CyutieVM.CommandLine;
using CyutieVM.Core;
using CyutieVM.Core.Compile.Depth;
using CyutieVM.Core.Protection.Model;

namespace CyutieVM.Reports;

internal sealed class BuildReport
{
    private const int LabelWidth = 16;

    public required ProtectionResult Result { get; init; }

    /// <summary>The options after the config file was applied.</summary>
    public required CompileOptions Options { get; init; }

    public required BuildArguments Arguments { get; init; }

    public required string Mark { get; init; }

    public required string Input { get; init; }

    /// <summary>Methods with a body in the selection. The whole input is counted without a selection.</summary>
    public required int MethodsWithBody { get; init; }

    private ProtectionPlan Plan => Options.Protections;

    public void Write(TextWriter writer)
    {
        var report = Result.Report;

        writer.WriteLine($"{Input} -> {Arguments.OutputPath}");
        Line(writer, "selection", Selection());
        WriteEngine(writer, report);
        WriteDepth(writer);
        Line(writer, "keys", Keys());
        Line(writer, "hardening", Options.Extraction == ExtractionPolicy.Hardening ? "on" : "off");
        Line(writer, "protections", Protections());
        Lines(writer, "anti-debug", Result.AntiDebug);
        if (Result.ParserTricks.Count > 0) Line(writer, "parser tricks", string.Join(", ", Result.ParserTricks));
        WriteSecret(writer, report);

        if (Options.NameStyle != InjectedNameStyle.Chosen)
            Line(writer, "names", Names());

        // A build that protects its output again counts that output as the input of the outermost compile.
        var considered = report.MethodsVirtualized + report.MethodsRefused;
        var counted = LevelChain.Applies(Options) ? considered : MethodsWithBody;
        Line(writer, "virtualized", $"{counted - report.MethodsRefused} of {counted} methods");
        if (report.LoopsUnrolled + report.LoopsCopied > 0)
            Line(writer, "loops", $"{report.LoopsUnrolled} written out and {report.LoopsCopied} copied");
        if (report.Paths > 0) Line(writer, "paths", $"{report.Paths} places pick a copy of the same code in each run");

        if (considered > counted)
            Line(writer, "with additions", $"{report.MethodsVirtualized} of {considered} methods in the engine, "
                                           + $"{considered - counted} added by this build");
        var exposure = report.Exposure;
        Line(writer, "kept as CLR", report.MethodsRefused == 0
            ? "0"
            : $"{report.MethodsRefused}, {exposure.KeptBytes} bytes of IL");
        foreach (var kept in Result.Diagnostics.OfType<MethodRefusal>())
            Line(writer, string.Empty,
                $"{NameOf(kept)}, {(Arguments.ExplainRefusals ? kept.Reason : Brief(kept.Reason))}");
        if (report.MethodsUnselected > 0)
            Line(writer, "not selected", $"{report.MethodsUnselected} kept as CLR");
        if (exposure.HostShims > 0)
            Line(writer, "host shims", $"{exposure.HostShims}, {exposure.HostShimBytes} bytes of IL the host runs");
        if (exposure.HeldWritten + exposure.HeldCompilerMade + exposure.HeldAdded > 0)
            Line(writer, "held by host", $"CLR types: {exposure.HeldWritten} written, {exposure.HeldCompilerMade} "
                                         + $"compiler made and {exposure.HeldAdded} added by this build");
        Line(writer, "crosses to",
            $"{Counted(exposure.HostMembers, "framework member")}, {Counted(exposure.HostTypes, "framework type")}");

        Line(writer, "blob", $"{report.BytecodeSize} bytes");
    }

    private string Selection()
    {
        if (Arguments.Types is { } types) return $"types [{string.Join(",", types)}]";

        return Arguments.Methods is { } methods ? $"methods [{string.Join(",", methods)}]" : "whole module";
    }

    private string Keys()
    {
        if (Arguments.UseDevelopmentKeys) return "fixed development keys that must not ship";

        return Arguments.Nonce is { } nonce ? $"mark '{Mark}', nonce {nonce}" : $"fresh, mark '{Mark}'";
    }

    private string Names()
    {
        return Options.NameStyle == InjectedNameStyle.Traceable
            ? "traceable in a development build that must not ship"
            : Options.NameStyle.ToString().ToLowerInvariant();
    }

    private void WriteEngine(TextWriter writer, ProtectionReport report)
    {
        if (report.EngineTypes == 0)
        {
            Line(writer, "engine", "bench");

            return;
        }

        Line(writer, "engine", $"generated, {report.EngineTypes} types");
        Lines(writer, "forms", report.EngineServes);

        var refused = report.EngineHostCalls - report.EngineHostCallsResolved;
        var entries = report.EngineCallEntries == 1 ? "entry point" : "entry points";
        Line(writer, "host calls",
            $"{report.EngineHostCalls} through {report.EngineCallEntries} {entries}"
            + (refused > 0 ? $", {refused} throw where they are reached" : string.Empty));
        foreach (var refusal in report.EngineHostCallRefusals)
            Line(writer, string.Empty, refusal);

        if (report.ImageReaders > 0)
            Line(writer, "tamper binding",
                $"{Counted(report.ImageReaders, "reading")} of the assembly, {report.QuietImageReaders} give wrong "
                + "results silently");
        if (report.LateRoutines > 0)
            Line(writer, "late numbers", $"{Counted(report.LateRoutines, "routine")} work them out only as they run");
        if (Options.StrictBinding is not BoundSystem.None)
            Line(writer, "strict binding", $"runs on x64 {Options.StrictBinding} only");
        if (Options.NativeAot)
            Line(writer, "tamper binding", "none because a program published with Native AOT has no assembly to read");
        Line(writer, "plain values", $"formed in {Counted(report.FormedValues, "place")}");
    }

    private void WriteDepth(TextWriter writer)
    {
        if (Options.Depth > 0)
            Line(writer, "depth", Options.Depth == 1 ? "1 level" : $"{Options.Depth} levels");

        if (Options.MethodDepths.Count > 0)
            Line(writer, "placed",
                string.Join(", ", Options.MethodDepths.Select(one => $"{one.Key.Name} at {one.Value}")));

        foreach (var refusal in Result.Diagnostics.OfType<LevelRefusal>())
            Line(writer, string.Empty, $"not placed, {refusal.Reason}");
    }

    private void WriteSecret(TextWriter writer, ProtectionReport report)
    {
        if (Options.Secret is null) return;

        var regions = report.SecretRegions == 1 ? "region" : "regions";
        Line(writer, "secret",
            $"{Options.SecretGuard} at {report.SecretRegions} {regions}, {Options.SecretRounds} rounds");

        if (report.SecretStrength is not { } strength) return;

        Line(writer, "secret strength",
            $"at most {strength.UpperBoundBits:F0} bits over {strength.Characters} characters"
            + (strength.IsBelowClaim || strength.Repeats ? ", too weak for what it guards" : string.Empty));
    }

    private string Protections()
    {
        // Traps are a part of anti-debug.
        var selected = ProtectionOrder.Of(ProtectionRegistry.Describe(), Plan)
            .Where(entry => entry.Protection.Name != ProtectionRegistry.Traps
                            || Options.AntiDebug != AntiDebugLevel.Off);
        var names = selected.Select(entry =>
        {
            var aimed = Plan.Protections
                .Where(selection => selection.Name == entry.Protection.Name && selection.Stage is not null)
                .Select(selection => $"{selection.Stage} x{selection.Times}")
                .ToList();
            var named = entry.Times > 1 ? $"{entry.Protection.Name} x{entry.Times}" : entry.Protection.Name;

            return aimed.Count > 0 ? $"{named} ({string.Join(", ", aimed)})" : named;
        });

        return string.Join(", ", names) + (Plan.Rounds > 1 ? $", {Plan.Rounds} rounds" : string.Empty);
    }

    private static string NameOf(MethodRefusal kept)
    {
        var declaring = kept.Method?.DeclaringType?.Name?.ToString();

        return declaring is null ? kept.OriginalName : $"{declaring}.{kept.OriginalName}";
    }

    private static string Brief(string reason)
    {
        var cut = reason.IndexOf(". ", StringComparison.Ordinal);

        return cut < 0 ? reason : reason[..(cut + 1)];
    }

    private static void Lines(TextWriter writer, string label, IReadOnlyList<string> values)
    {
        for (var at = 0; at < values.Count; at++)
            Line(writer, at == 0 ? label : string.Empty, values[at]);
    }

    private static void Line(TextWriter writer, string label, string value)
    {
        writer.WriteLine($"  {label.PadRight(LabelWidth)}: {value}");
    }

    private static string Counted(int count, string noun)
    {
        return count == 1 ? $"1 {noun}" : $"{count} {noun}s";
    }
}
