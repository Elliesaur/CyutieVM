using System.Globalization;
using CyutieVM.Core.Compile.Options;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Providers.ExtentAndLifetime;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Compile.Depth;

/// <summary>Prevents the engine of one level from choosing a form used by the engine next to it.</summary>
internal static class LevelNarrowing
{
    internal readonly record struct RemovedForm(Requirement Requirement, string Form);

    /// <summary>Rejects a configuration that pins one requirement to one form at two adjacent engines.</summary>
    public static void RefusePins(EngineEnvelope envelope, int deepest)
    {
        for (var engine = 0; engine < deepest; engine++)
        {
            if (!envelope.FixedAt.TryGetValue(engine, out var inner)
                || !envelope.FixedAt.TryGetValue(engine + 1, out var outer))
                continue;

            foreach (var (requirement, form) in inner)
                if (outer.TryGetValue(requirement, out var other) && string.Equals(form, other, StringComparison.Ordinal))
                    throw new NotSupportedException(
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"This build fixes {requirement} as '{form}' at engine {engine} and at engine {engine + 1} "
                            + $"(level {deepest - engine} and level {deepest - engine - 1}). Adjacent levels may not "
                            + $"use the same form for {requirement}. Fix another form at one of them."));
        }
    }

    /// <summary>Returns the forms its neighbours use. The engine of a level may not choose them.</summary>
    public static IReadOnlyList<RemovedForm> Bars(EngineEnvelope own, FormDescription? beneath, EngineEnvelope whole, int engine)
    {
        List<RemovedForm> bars = [];
        if (beneath is not null)
            foreach (var (requirement, chosen) in beneath.Forms)
                bars.Add(new RemovedForm(requirement, chosen.Form));

        if (whole.FixedAt.TryGetValue(engine + 1, out var above))
            foreach (var (requirement, form) in above)
                if (!bars.Contains(new RemovedForm(requirement, form)))
                    bars.Add(new RemovedForm(requirement, form));

        // A form that is the only one every set may choose is never barred. Some sets would have no form left.
        return
        [
            .. bars.Where(one => own.FixedForm(one.Requirement) is null && !ServesEverySetAlone(one.Requirement, one.Form))
        ];
    }

    public static EngineEnvelope Narrow(EngineEnvelope envelope, IReadOnlyList<RemovedForm> bars, int level)
    {
        if (bars.Count == 0 || envelope.Supplied is not null) return envelope;

        var catalog = new FormCatalog(FormCatalog.Providers);
        Dictionary<Requirement, IReadOnlyList<string>> permitted = new(envelope.AllowedForms);
        foreach (var group in bars.GroupBy(one => one.Requirement))
        {
            var requirement = group.Key;
            IEnumerable<string> open = envelope.AllowedForms.TryGetValue(requirement, out var stated) && stated.Count > 0
                ? stated
                : catalog.ProvidersFor(requirement)
                    .Where(provider => provider.IsDrawn)
                    .Select(provider => provider.Form);

            var left = open.Where(form => group.All(one => !string.Equals(one.Form, form, StringComparison.Ordinal))).ToList();
            if (left.Count < FormComposer.FewestToChooseBetween)
                throw new NotSupportedException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Level {level} cannot choose a form of {requirement} other than "
                        + $"{string.Join(", ", group.Select(one => $"'{one.Form}'"))} used by the levels next to it: "
                        + $"{left.Count} form{(left.Count == 1 ? string.Empty : "s")} remain and a draw needs "
                        + $"{FormComposer.FewestToChooseBetween}. Permit more forms of {requirement}."));

            permitted[requirement] = left;
        }

        return envelope with { AllowedForms = permitted };
    }

    /// <summary>Excludes the state home of the engine beneath.</summary>
    public static EngineEnvelope NarrowByHome(EngineEnvelope envelope, FormDescription? beneath)
    {
        if (envelope.Supplied is not null
            || beneath is null
            || !beneath.Forms.TryGetValue(Requirement.ExtentAndLifetime, out var chosen))
            return envelope;

        return envelope with
        {
            BarredHomes = [.. envelope.BarredHomes, StateHomes.Named(StateHomes.Of(chosen.Parameters))]
        };
    }

    /// <summary>Excludes the call protocol of the engine beneath.</summary>
    public static EngineEnvelope NarrowByName(EngineEnvelope envelope, FormDescription? beneath)
    {
        if (envelope.Supplied is not null
            || beneath is null
            || !beneath.Forms.TryGetValue(Requirement.Activation, out var chosen))
            return envelope;

        return envelope with
        {
            BarredProtocols = [.. envelope.BarredProtocols, CallProtocols.Named(CallProtocols.Of(chosen.Parameters))]
        };
    }

    /// <summary>Excludes the storage count of the engine beneath.</summary>
    public static EngineEnvelope NarrowByCount(EngineEnvelope envelope, FormDescription? beneath)
    {
        if (envelope.Supplied is not null
            || beneath is null
            || !beneath.Forms.ContainsKey(Requirement.Masking))
            return envelope;

        return envelope with { BarredStorages = [.. envelope.BarredStorages, RelationStorages.Of(beneath)] };
    }

    /// <summary>Rejects a level whose engine uses a form that the engine beneath it also uses.</summary>
    public static void RefuseShared(FormDescription? beneath, FormDescription? picked, int level)
    {
        if (beneath is null || picked is null) return;

        foreach (var (requirement, chosen) in picked.Forms)
            if (beneath.Chose(requirement, chosen.Form) && !ServesEverySetAlone(requirement, chosen.Form))
                throw new NotSupportedException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Level {level} drew {requirement} as '{chosen.Form}' and level {level + 1} uses the same. "
                        + $"Adjacent levels may not use the same form of {requirement}."));
    }

    private static bool ServesEverySetAlone(Requirement requirement, string form)
    {
        var unconditional = FormCatalog.Providers
            .Where(provider => provider.Requirement == requirement && provider is not IFitsSet)
            .ToList();

        return unconditional.Count == 1 && string.Equals(unconditional[0].Form, form, StringComparison.Ordinal);
    }

    /// <summary>Describes the narrowed requirements that the engine of a level supports.</summary>
    public static string Describe(IReadOnlyList<RemovedForm> bars, FormDescription? picked)
    {
        var narrowed = bars
            .Where(one => picked is not null && picked.Forms.ContainsKey(one.Requirement))
            .GroupBy(one => one.Requirement)
            .Select(group => $"{group.Key} not {string.Join(" or ", group.Select(one => $"'{one.Form}'"))}")
            .ToList();

        var called = picked is not null && picked.Forms.TryGetValue(Requirement.Activation, out var activation)
            ? $", calls {CallProtocols.Named(CallProtocols.Of(activation.Parameters))}"
            : string.Empty;

        return (narrowed.Count == 0 ? "no requirement narrowed" : "narrowed " + string.Join(", ", narrowed)) + called;
    }
}
