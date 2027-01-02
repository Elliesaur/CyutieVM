using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Lift;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Drive;

internal static class ProbeSweep
{
    public static IReadOnlyList<ProbeReading> Of(EngineProbe probe, IReadOnlyList<ulong> seeds)
    {
        List<ProbeReading> readings = [];
        for (var at = 0; at < seeds.Count; at++) readings.Add(Read(probe, seeds[at], at));

        return readings;
    }

    private static ProbeReading Read(EngineProbe probe, ulong seed, int at)
    {
        EngineRunner engine;
        try
        {
            engine = EngineRunner.Of(
                new DriveRequest
                {
                    Name = $"driven{probe.Name.Replace("-", string.Empty, StringComparison.Ordinal)}{at}{seed:x16}",
                    Programs = probe.Programs,
                    Seed = seed
                });
        }
        catch (Exception refused) when (refused is EmissionException or FormCompositionException
                                           or MeaningLiftRefusal or InvalidOperationException
                                           or NotSupportedException or ArgumentException
                                           or IOException)
        {
            return new ProbeReading
            {
                Probe = probe.Name,
                Seed = seed,
                Verdict = probe.RefusalReason is { } refusing && refused.Message.Contains(refusing, StringComparison.Ordinal)
                    ? "sound: the shape was refused where it was written"
                    : "not written",
                Refused = $"{refused.GetType().Name}: {refused.Message}"
            };
        }

        using var run = engine;
        var declined = Declined(engine.Apis.Drive);
        if (probe.RefusalReason is { } refuses)
            return new ProbeReading
            {
                Probe = probe.Name,
                Seed = seed,
                Bound = engine.Description.Set.ActivationBound,
                Forms = ListForms(engine.Description),
                Result = "not entered",
                Verdict = declined.Any(reason => reason.Contains(refuses, StringComparison.Ordinal))
                    ? "sound: the drive declined the shape it refuses"
                    : "wrong: the drive wrote a shape it refuses",
                Declined = declined
            };

        var result = engine.Enter(probe.Inputs);
        (string? Read, ulong? Result) carried = (null, null);
        if (probe.IsResumed) carried = Stored(probe, engine, ref result);

        return new ProbeReading
        {
            Probe = probe.Name,
            Seed = seed,
            Bound = engine.Description.Set.ActivationBound,
            Forms = ListForms(engine.Description),
            Placements = ListPlacements(probe, engine),
            Result = result.ToString(),
            Stored = carried.Read,
            Verdict = probe.IsResumed ? Stopped(probe, result, carried) : Verdict(probe, result),
            Declined = declined
        };
    }

    private static (string? Read, ulong? Result) Stored(
        EngineProbe probe, EngineRunner engine, ref DriveResult result)
    {
        for (var round = 0; round < probe.RepeatCount; round++)
        {
            if (round > 0) result = engine.Enter(probe.Inputs);

            if (result.Word is not { } named) return ($"round {round + 1} of {probe.RepeatCount} did not stop", null);

            if (engine.Resumes(named) is { } why) return ($"round {round + 1} of {probe.RepeatCount}: {why}", null);

            var reports = engine.Reported().Count;
            if (reports != round + 1)
                return ($"round {round + 1} of {probe.RepeatCount} ends with {reports} reports", null);
        }

        var reported = engine.Reported().Result;

        return ($"{probe.RepeatCount} rounds, result 0x{reported:X}", reported);
    }

    private static string Stopped(EngineProbe probe, DriveResult result, (string? Read, ulong? Result) carried)
    {
        if (result.Word is null)
            return $"a fault left the machine where a stop specifies a resumption: {result.Raised}";

        if (carried.Result is not { } word) return $"wrong: {carried.Read ?? "no round ran"}";

        return word == probe.ExpectedValue
            ? $"sound: a resumed program reports 0x{probe.ExpectedValue:X} over {probe.RepeatCount} rounds"
            : $"wrong: a resumed program reports 0x{word:X} where 0x{probe.ExpectedValue:X} is expected";
    }

    private static string Verdict(EngineProbe probe, DriveResult result)
    {
        if (probe.HasEscapingFault)
            return result.Word is { } held
                ? $"wrong: returned 0x{held:X} where a fault no receiver accepts leaves the machine"
                : $"sound: a fault no receiver accepts left the machine with {result.Raised}";

        if (result.Word is not { } word)
            return $"a fault left the machine where it returns 0x{probe.ExpectedValue:X}";

        if (word == probe.ExpectedValue) return $"sound: returned 0x{probe.ExpectedValue:X}";

        if (probe.DefectValue == word)
            return $"the defect reads: {probe.DefectMeaning}. The program expects 0x{probe.ExpectedValue:X}";

        return $"wrong: returned 0x{word:X} where the program expects 0x{probe.ExpectedValue:X}";
    }

    private static IReadOnlyList<string> ListForms(FormDescription description)
    {
        List<string> picked = [];
        foreach (var requirement in Enum.GetValues<Requirement>())
            if (description.Forms.TryGetValue(requirement, out var chosen))
                picked.Add($"{requirement} as '{chosen.Form}'");

        return picked;
    }

    private static IReadOnlyList<string> ListPlacements(EngineProbe probe, EngineRunner engine)
    {
        List<string> placed = [];
        foreach (var program in probe.Programs)
        {
            List<string> values = [];
            foreach (var (value, placement) in engine.PlacementsOf(program.Id)
                         .OrderBy(static held => held.Key.Id))
                values.Add(
                    value.Lifetime is LifetimeClass.Activation
                        ? $"v{value.Id} Activation at record offset {string.Join(",", placement.At)}"
                        : $"v{value.Id} {value.Lifetime} at {placement.Where} "
                          + string.Join(",", placement.At));

            placed.Add($"program {program.Id}: {(values.Count == 0 ? "nothing placed" : string.Join("; ", values))}");
        }

        return placed;
    }

    private static IReadOnlyList<string> Declined(ProgramDriveTally drive)
    {
        List<string> declined = [];
        foreach (var (reason, times) in drive.Reasons) declined.Add($"{times}x {reason}");

        return declined;
    }
}
