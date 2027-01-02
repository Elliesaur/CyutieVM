using System.Runtime.CompilerServices;
using CyutieVM.Core.Compile.Options;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Providers.Program;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

internal sealed class FormComposer
{
    /// <summary>The fewest forms an envelope may leave a requirement.</summary>
    public const int FewestToChooseBetween = 2;

    private const ulong Domain = 0x46_4F_52_4D_44_52_41_57UL;

    private const ulong FirstNominated = 0x0123_4567_89AB_CDEFUL;

    private const ulong SecondNominated = 0xFEDC_BA98_7654_3210UL;

    private const ulong MaskedValues = 6;

    private const ulong FastProgramDomain = 0x46_41_53_54_50_52_4F_47UL;

    private const ulong RedrawDomain = 0x52_45_44_52_41_57_4D_4BUL;

    private const int MostRedraws = 16;

    private static readonly IReadOnlyList<ulong> Nominated =
        [0UL, 1UL, 2UL, 0x20UL, 0x7FFF_FFFF_FFFF_FFFFUL, 0xFFFF_FFFF_FFFF_FFFFUL];

    private readonly FormCatalog _catalog;
    private readonly ConditionalWeakTable<FormChoice, RelationReading> _relationReadings = new();

    public FormComposer(FormCatalog catalog)
    {
        _catalog = catalog;
    }

    public FormDescription Draw(
        RequirementSet set, ulong seed, EngineEnvelope? envelope = null, ReadOnlyMemory<byte> watermark = default)
    {
        _catalog.AssertServes(set);

        var description = FormDescription.Over(set, envelope);
        var words = new WordStream(seed, Domain);
        foreach (var requirement in FormDependencies.Order)
        {
            // Consume both values even for an unneeded requirement to keep the other choices stable.
            var choice = words.Next();
            var own = words.Next();

            if (!set.Needs(requirement)) continue;

            var (provider, chosen) = Chose(requirement, envelope, description, choice, own);

            AssertChose(provider, chosen);
            AssertPublishes(provider, chosen.Parameters);

            foreach (var need in provider.Requires)
                if (GetUnmetReason(description, chosen, need) is { } unmet)
                    throw new FormCompositionException(
                        $"This draw {unmet}. This is a defect in how the forms are registered.");

            description = description.With(chosen);

            // The watermark changes the words a mask is made from. A mask is drawn for the ones it gets.
            if (requirement is Requirement.Seed && !watermark.IsEmpty) description = description.Watermarked(watermark);
        }

        if (envelope?.MixesProgramForms == true && set.Needs(Requirement.Program))
            description = WithFastProgram(description, envelope, seed);

        List<string> unencodable = [];
        RejectTooSmallEncoding(description, unencodable);
        if (unencodable.Count > 0)
            throw new FormCompositionException($"This draw {string.Join("; it ", unencodable)}.");

        return description;
    }

    public void Check(FormDescription description)
    {
        List<string> refusals = [];
        var envelope = description.Envelope;

        foreach (var requirement in description.Set.Members)
        {
            if (requirement is Requirement.Progress) continue;

            if (!description.Forms.ContainsKey(requirement))
                refusals.Add($"needs {requirement} and chooses no form for it");
        }

        foreach (var (requirement, chosen) in description.Forms)
            if (!description.Set.Needs(requirement))
                refusals.Add(
                    $"chooses {requirement} as '{chosen.Form}' that this build's engine does not serve");

        if (envelope is not null && envelope.FixedAt.TryGetValue(envelope.Engine, out var fixes))
            foreach (var (requirement, form) in fixes)
                if (!description.Set.Needs(requirement))
                    refusals.Add(
                        $"fixes {requirement} as '{form}' at engine {envelope.Engine} that does not serve it");

        foreach (var requirement in FormDependencies.Order)
        {
            if (!description.Forms.TryGetValue(requirement, out var chosen)) continue;

            var provider = _catalog.Find(requirement, chosen.Form);
            if (provider is null)
            {
                refusals.Add($"chooses {requirement} as '{chosen.Form}' that no provider implements");

                continue;
            }

            foreach (var capability in provider.Capabilities)
                if (!chosen.Parameters.Publishes(capability))
                    refusals.Add(
                        $"chooses {requirement} as '{chosen.Form}' with parameters publishing no "
                        + $"'{capability}'");

            foreach (var published in chosen.Parameters.Capabilities)
                if (!provider.Capabilities.Contains(published))
                    refusals.Add(
                        $"chooses {requirement} as '{chosen.Form}' with parameters publishing '{published}' that the "
                        + "form does not");

            if (envelope?.GetNotPermittedReason(requirement, chosen.Form) is { } barred)
                refusals.Add($"chooses {requirement} as '{chosen.Form}' and {barred}");

            if (chosen.EmitsPerSlot != provider.EmitsPerSlot)
                refusals.Add(
                    $"chooses {requirement} as '{chosen.Form}' that is emitted "
                    + $"{(provider.EmitsPerSlot ? "once a slot" : "once")} and declares a form emitted "
                    + $"{(chosen.EmitsPerSlot ? "once a slot" : "once")}");

            foreach (var need in provider.Requires)
                if (GetUnmetReason(description, chosen, need) is { } unmet)
                    refusals.Add(unmet);
        }

        RefuseFastProgram(description, refusals);
        RejectTooSmallEncoding(description, refusals);
        RejectSeedWithoutKeyBytes(description, refusals);
        refusals.AddRange(FindTellingLocations(description));
        ClaimedRun.RefuseOverlap(description, refusals);
        ClaimedNeeds.RefuseEmptyClaim(description, refusals);
        EngineOpening.RefuseUnusedOpening(_catalog, description, refusals);

        if (refusals.Count > 0)
            throw new FormCompositionException($"This description {string.Join("; it ", refusals)}.");
    }

    private void RefuseFastProgram(FormDescription description, List<string> refusals)
    {
        if (description.FastProgram is not { } fast) return;

        if (_catalog.Find(Requirement.Program, fast.Form) is not { } provider)
        {
            refusals.Add($"chooses a second Program form '{fast.Form}' that no provider implements");

            return;
        }

        if (description.Envelope?.GetNotPermittedSecondReason(fast.Form) is { } barred)
            refusals.Add($"chooses a second Program form '{fast.Form}' and {barred}");

        foreach (var need in provider.Requires)
            if (GetUnmetReason(description, fast, need) is { } unmet)
                refusals.Add($"as its second Program form {unmet}");
    }

    private void RejectSeedWithoutKeyBytes(FormDescription description, List<string> refusals)
    {
        if (!description.Forms.TryGetValue(Requirement.Seed, out var chosen)) return;
        if (_catalog.Find(Requirement.Seed, chosen.Form) is not ISeedForm form) return;
        if (form.Recovered(FirstNominated, chosen.Parameters)
            != form.Recovered(SecondNominated, chosen.Parameters))
            return;

        refusals.Add(
            $"chooses Seed as '{chosen.Form}' with parameters whose recovery returns one value for two runs of "
            + "material. An artifact of it is bound to none of the material it contains");
    }

    // Says why a dump of the store would reveal which locations agree.
    private IReadOnlyList<string> FindTellingLocations(FormDescription description)
    {
        if (!description.Forms.TryGetValue(Requirement.Masking, out var chosen)) return [];
        if (!description.Forms.TryGetValue(Requirement.Seed, out var seeded)) return [];
        if (_catalog.Find(Requirement.Masking, chosen.Form) is not IMaskingForm relation) return [];
        if (_catalog.Find(Requirement.Seed, seeded.Form) is not ISeedForm seed) return [];

        if (_relationReadings.TryGetValue(chosen, out var read) && ReferenceEquals(read.Seed, seeded))
            return read.Refusals;

        List<string> found = [];
        var words = SeedWords.Over(description, seed.Recovered(FirstNominated, seeded.Parameters));
        List<FormChoice> storages = [chosen, .. RelationStorages.Variants(relation, chosen, description)];
        foreach (var lifetime in MaskingSites.Covered)
        foreach (var storage in storages)
        {
            RejectSharedWord(relation, storage, words, lifetime, found);
            RefuseRunInProgression(relation, storage, words, lifetime, found);
        }

        _relationReadings.AddOrUpdate(chosen, new RelationReading(seeded, found));

        return found;
    }

    private static void RejectSharedWord(
        IMaskingForm relation,
        FormChoice chosen,
        SeedWords words,
        LifetimeClass lifetime,
        List<string> refusals)
    {
        foreach (var meant in Nominated)
        {
            Dictionary<long, ulong> held = [];
            foreach (var position in MaskingSites.Positions)
            {
                var word = relation.Mask(
                    unchecked((long)meant),
                    MaskingSites.PlacementAt(lifetime, position),
                    words,
                    chosen.Parameters);

                if (held.TryAdd(word, position)) continue;

                refusals.Add(
                    $"chooses Masking as '{chosen.Form}' that holds {meant:X16} at positions {held[word]} and "
                    + $"{position} of the {StoredClasses.Named(lifetime)} class as the one value {word:X16}. A dump of "
                    + "the store reveals the locations that agree");

                return;
            }
        }
    }

    private static void RefuseRunInProgression(
        IMaskingForm relation,
        FormChoice chosen,
        SeedWords words,
        LifetimeClass lifetime,
        List<string> refusals)
    {
        List<ulong> laid = [];
        for (var position = 0UL; position < MaskedValues; position++)
            laid.Add(
                unchecked((ulong)relation.Mask(
                    unchecked((long)position),
                    MaskingSites.PlacementAt(lifetime, position),
                    words,
                    chosen.Parameters)));

        var step = unchecked(laid[1] - laid[0]);
        for (var at = 2; at < laid.Count; at++)
            if (unchecked(laid[at] - laid[at - 1]) != step)
                return;

        refusals.Add(
            $"chooses Masking as '{chosen.Form}' that holds the first {MaskedValues} values of the "
            + $"{StoredClasses.Named(lifetime)} class at their own positions as a run stepping by {step:X16}. A dump "
            + "of the store reveals the step that a written program's material is stored under");
    }

    // The second Program form draws from its own stream to keep every other choice unchanged. It shares the first
    // form's reader and blocks.
    private FormDescription WithFastProgram(FormDescription description, EngineEnvelope envelope, ulong seed)
    {
        var primary = description.Of(Requirement.Program);
        if (primary.Form != ProgramBodiesProvider.Name) return description;

        // A form that the envelope fixes only applies to the first Program form.
        List<IFormProvider> forms =
        [
            .. Fitting(_catalog.ProvidersFor(Requirement.Program), description.Set)
                .Where(provider => provider.Form != primary.Form && PositionReader.Serves(provider.Form)
                                   && envelope.GetNotPermittedSecondReason(provider.Form) is null
                                   && (provider.IsDrawn || envelope.Lists(Requirement.Program, provider.Form)))
        ];
        if (forms.Count == 0)
            throw new FormCompositionException(
                $"This envelope mixes Program forms and leaves none beside '{primary.Form}' that runs a program fast.");

        var words = new WordStream(seed, FastProgramDomain);
        var provider = forms[(int)(words.Next() % (ulong)forms.Count)];
        var drawn = provider.Choose(words.Next(), description);
        var chosen = new FormChoice(
            drawn.Requirement, drawn.Form, PlacedBlocks.Shared(primary.Parameters, drawn.Parameters))
        {
            EmitsPerSlot = drawn.EmitsPerSlot
        };

        AssertChose(provider, chosen);
        AssertPublishes(provider, chosen.Parameters);
        foreach (var need in provider.Requires)
            if (GetUnmetReason(description, chosen, need) is { } unmet)
                throw new FormCompositionException(
                    $"This draw's second Program form {unmet}. A pair of Program forms has to meet that as the first "
                    + "does.");

        return description.WithFastProgram(chosen);
    }

    private (IFormProvider Provider, FormChoice Chosen) Chose(
        Requirement requirement,
        EngineEnvelope? envelope,
        FormDescription description,
        ulong choice,
        ulong own)
    {
        var forms = Fitting(Permitted(requirement, envelope), description.Set);
        var provider = forms[(int)(choice % (ulong)forms.Count)];

        // Replace the flattened form only after it is drawn to keep other builds unchanged.
        if (envelope?.AvoidsFlattening == true && provider.Form == ProgramBodiesProvider.Name
                                               && FasterSiblings(forms) is { Count: > 0 } siblings)
            provider = siblings[(int)(choice % (ulong)siblings.Count)];

        return (provider, requirement is Requirement.Masking
            ? ChooseMasking(provider, own, description)
            : provider.Choose(own, description));
    }

    // A few choices store one value alike at two locations. Another one is drawn in their place.
    private FormChoice ChooseMasking(IFormProvider provider, ulong own, FormDescription description)
    {
        var chosen = provider.Choose(own, description);
        var words = new WordStream(own, RedrawDomain);
        for (var redraw = 0; redraw < MostRedraws && FindTellingLocations(description.With(chosen)).Count > 0; redraw++)
            chosen = provider.Choose(words.Next(), description);

        return chosen;
    }

    // The forms that use the flattened form's reader and run every program without returning to the walk.
    private static List<IFormProvider> FasterSiblings(IReadOnlyList<IFormProvider> forms)
    {
        return
        [
            .. forms.Where(provider => provider.Form != ProgramBodiesProvider.Name
                                       && PositionReader.Serves(provider.Form))
        ];
    }

    private static string? GetUnmetReason(FormDescription description, FormChoice chosen, FormNeed need)
    {
        if (!FormDependencies.Permits(chosen.Requirement, need.Of))
            return $"{Asker(chosen, need)} and may not build on {need.Of}";

        if (!description.Set.Needs(need.Of))
            return $"{Asker(chosen, need)} and does not serve {need.Of}";

        if (!description.Forms.TryGetValue(need.Of, out var beneath))
            return $"{Asker(chosen, need)} and chooses no form for {need.Of}";

        return beneath.Parameters.Publishes(need.Capability)
            ? null
            : $"{Asker(chosen, need)} and chooses {need.Of} as '{beneath.Form}' that does not publish it";
    }

    private static string Asker(FormChoice chosen, FormNeed need)
    {
        return $"chooses {chosen.Requirement} as '{chosen.Form}' that needs {need}";
    }

    private void RejectTooSmallEncoding(FormDescription description, List<string> refusals)
    {
        if (!description.Forms.TryGetValue(Requirement.Program, out var chosen)) return;

        RejectTooSmallEncoding(description, chosen, refusals);
        if (description.FastProgram is { } fast) RejectTooSmallEncoding(description, fast, refusals);
    }

    // Either Program form may write any program of the set.
    private void RejectTooSmallEncoding(FormDescription description, FormChoice chosen, List<string> refusals)
    {
        if (_catalog.Find(Requirement.Program, chosen.Form) is not IProgramForm program) return;

        var recovered = program.Recovers(chosen.Parameters);
        foreach (var effect in ServedEffects.Of(description.Set))
            if (!recovered.Contains(effect))
                refusals.Add(
                    $"needs a requirement whose programs state {effect} and encodes them as '{chosen.Form}' that "
                    + "recovers no such operation");
    }

    private static IReadOnlyList<IFormProvider> Fitting(IReadOnlyList<IFormProvider> forms, RequirementSet set)
    {
        if (forms is [IFitsSet only] && only.GetMisfitReason(set) is { } reason)
            throw new FormCompositionException($"The form '{forms[0].Form}' does not fit this program. {reason}.");

        if (forms.Count < FewestToChooseBetween) return forms;

        List<IFormProvider> fitting = [];
        foreach (var provider in forms)
            if (provider is not IFitsSet one || one.GetMisfitReason(set) is null)
                fitting.Add(provider);

        return fitting.Count > 0 ? fitting : forms;
    }

    private IReadOnlyList<IFormProvider> Permitted(Requirement requirement, EngineEnvelope? envelope)
    {
        var forms = _catalog.ProvidersFor(requirement);
        if (envelope is null) return [.. forms.Where(provider => provider.IsDrawn)];

        // The minimum number of choices does not apply to a fixed form.
        if (envelope.FixedForm(requirement) is { } fixedForm)
            return [_catalog.Find(requirement, fixedForm)
                    ?? throw new FormCompositionException(
                        $"This envelope fixes {requirement} as '{fixedForm}' at engine {envelope.Engine} but no "
                        + "provider implements that form.")];

        List<IFormProvider> allowed = [];
        foreach (var provider in forms)
            if (envelope.GetNotPermittedReason(requirement, provider.Form) is null
                && (provider.IsDrawn || envelope.Lists(requirement, provider.Form)))
                allowed.Add(provider);

        if (allowed.Count < FewestToChooseBetween)
            throw new FormCompositionException(
                $"This envelope leaves {requirement} {(allowed.Count == 0 ? "no form" : "one form")} to draw from and "
                + "an engine chosen inside it has chosen nothing for that requirement.");

        return allowed;
    }

    private static void AssertChose(IFormProvider provider, FormChoice chosen)
    {
        if (chosen is null)
            throw new FormCompositionException(
                $"The {provider.Requirement} form '{provider.Form}' chose nothing.");

        if (chosen.Requirement != provider.Requirement
            || !string.Equals(chosen.Form, provider.Form, StringComparison.Ordinal))
            throw new FormCompositionException(
                $"The {provider.Requirement} form '{provider.Form}' returned {chosen.Requirement} as '{chosen.Form}' "
                + "but no provider implements that form.");

        if (chosen.EmitsPerSlot == provider.EmitsPerSlot) return;

        throw new FormCompositionException(
            $"The {provider.Requirement} form '{provider.Form}' is emitted "
            + $"{(provider.EmitsPerSlot ? "once a slot" : "once")} but returned a form emitted "
            + $"{(chosen.EmitsPerSlot ? "once a slot" : "once")}. An emission would read the one declaration and the "
            + "catalog the other.");
    }

    private static void AssertPublishes(IFormProvider provider, FormParameters parameters)
    {
        foreach (var capability in provider.Capabilities)
            if (!parameters.Publishes(capability))
                throw new FormCompositionException(
                    $"The {provider.Requirement} form '{provider.Form}' publishes '{capability}' but drew parameters "
                    + "that do not. What a form above may rely on would depend on the draw.");

        foreach (var published in parameters.Capabilities)
            if (!provider.Capabilities.Contains(published))
                throw new FormCompositionException(
                    $"The {provider.Requirement} form '{provider.Form}' drew parameters publishing '{published}' that "
                    + "the form does not publish. The catalog had no way to refuse a need on it.");
    }
}
