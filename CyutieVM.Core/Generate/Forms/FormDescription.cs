using CyutieVM.Core.Compile.Options;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

internal sealed partial class FormDescription
{
    private readonly Dictionary<Requirement, FormChoice> _forms;

    private FormDescription(
        RequirementSet set,
        EngineEnvelope? envelope,
        Dictionary<Requirement, FormChoice> forms,
        FormChoice? fastProgram = null)
    {
        Set = set;
        Envelope = envelope;
        _forms = forms;
        FastProgram = fastProgram;
        HasSuppliedDescription = envelope?.Supplied is not null;
    }

    public RequirementSet Set { get; }

    /// <summary>Gets the licensee's envelope or <c>null</c> without one.</summary>
    public EngineEnvelope? Envelope { get; }

    public IReadOnlyDictionary<Requirement, FormChoice> Forms => _forms;

    /// <summary>Gets the second Program form for fast programs or <see langword="null" />.</summary>
    public FormChoice? FastProgram { get; }

    /// <summary>Gets whether an envelope anywhere in this pins a description of its own.</summary>
    public bool HasSuppliedDescription { get; }

    public static FormDescription Over(RequirementSet set, EngineEnvelope? envelope = null)
    {
        return new FormDescription(set, envelope, []);
    }

    public static FormDescription FromEnvelope(EngineEnvelope envelope, RequirementSet set)
    {
        var supplied = PinEnvelope(envelope);
        if (!supplied.Set.Equals(set))
            throw new FormCompositionException(
                "This envelope pins a description that was chosen for other requirements or other program bounds than "
                + "this build's. Its forms describe a different engine.");

        return Read(envelope, supplied, set);
    }

    /// <summary>Reads a pinned description's forms over a set whose bounds are not yet known.</summary>
    public static FormDescription OverPinned(EngineEnvelope envelope, RequirementSet chosen)
    {
        return Read(envelope, PinEnvelope(envelope), chosen);
    }

    public FormDescription With(FormChoice form)
    {
        if (!Set.Needs(form.Requirement))
            throw new FormCompositionException(
                $"This build's engine does not serve {form.Requirement}. No artifact would use a form chosen for it.");

        if (_forms.ContainsKey(form.Requirement))
            throw new InvalidOperationException(
                $"This description already chose a form for {form.Requirement}.");

        var forms = new Dictionary<Requirement, FormChoice>(_forms) { [form.Requirement] = form };

        return new FormDescription(Set, Envelope, forms, FastProgram);
    }

    public FormDescription WithFastProgram(FormChoice form)
    {
        if (form.Requirement != Requirement.Program)
            throw new FormCompositionException(
                $"{form.Requirement} has a single form and cannot take a second Program form.");
        if (!_forms.TryGetValue(Requirement.Program, out var primary))
            throw new InvalidOperationException(
                "This description chose no Program form and cannot take a second one.");
        if (string.Equals(primary.Form, form.Form, StringComparison.Ordinal))
            throw new FormCompositionException(
                $"The second Program form '{form.Form}' is already the chosen form.");
        if (FastProgram is not null)
            throw new InvalidOperationException("This description already chose a second Program form.");

        return new FormDescription(Set, Envelope, _forms, form);
    }

    public FormDescription Watermarked(ReadOnlyMemory<byte> watermark)
    {
        if (!_forms.TryGetValue(Requirement.Seed, out var seed)) return this;

        var forms = new Dictionary<Requirement, FormChoice>(_forms)
        {
            [Requirement.Seed] = new FormChoice(
                seed.Requirement, seed.Form, seed.Parameters.Watermarked(watermark))
        };

        return new FormDescription(Set, Envelope, forms, FastProgram);
    }

    public FormChoice Of(Requirement requirement)
    {
        return _forms.TryGetValue(requirement, out var chosen)
            ? chosen
            : throw new InvalidOperationException($"This description chooses no form for {requirement}.");
    }

    public bool Chose(Requirement requirement, string form)
    {
        return _forms.TryGetValue(requirement, out var chosen)
            && string.Equals(chosen.Form, form, StringComparison.Ordinal);
    }

    public FormCostTable BuildCostTable(FormCatalog catalog)
    {
        List<(IFormProvider Form, FormParameters Parameters)> priced = [];
        foreach (var requirement in FormDependencies.Order)
        {
            if (!_forms.TryGetValue(requirement, out var chosen)) continue;

            var provider = catalog.Find(requirement, chosen.Form)
                ?? throw new FormCompositionException(
                    $"This description chose {requirement} as '{chosen.Form}' but no provider implements that form.");

            priced.Add((provider, chosen.Parameters));
        }

        return FormCostTable.Merging(priced);
    }

    public override bool Equals(object? obj)
    {
        if (obj is not FormDescription other
            || _forms.Count != other._forms.Count
            || !Set.Equals(other.Set)
            || !Equals(Envelope, other.Envelope))
            return false;

        foreach (var (requirement, chosen) in _forms)
            if (!other._forms.TryGetValue(requirement, out var theirs) || !chosen.Equals(theirs))
                return false;

        return true;
    }

    public override int GetHashCode()
    {
        var forms = 0;
        foreach (var (requirement, chosen) in _forms)
            forms ^= HashCode.Combine(requirement, chosen);

        return HashCode.Combine(Set, Envelope, forms);
    }

    private static FormDescription PinEnvelope(EngineEnvelope envelope)
    {
        return envelope.Supplied
               ?? throw new InvalidOperationException(
                   "This envelope pins no description and has no form to read.");
    }

    private static FormDescription Read(
        EngineEnvelope? envelope, FormDescription supplied, RequirementSet set)
    {
        List<string> refusals = [];
        var read = Over(set, envelope);
        foreach (var requirement in Enum.GetValues<Requirement>())
        {
            if (!supplied.Forms.TryGetValue(requirement, out var chosen)) continue;

            if (envelope?.GetNotPermittedReason(requirement, chosen.Form) is { } refused)
            {
                refusals.Add($"{requirement} as '{chosen.Form}' and {refused}");
                continue;
            }

            read = read.With(chosen);
        }

        if (supplied.FastProgram is { } fast)
        {
            if (envelope?.GetNotPermittedSecondReason(fast.Form) is { } refused)
                refusals.Add($"the second Program form as '{fast.Form}' and {refused}");
            else
                read = read.WithFastProgram(fast);
        }

        if (refusals.Count > 0)
            throw new FormCompositionException(
                $"This envelope pins {string.Join("; it pins ", refusals)}.");

        return read;
    }
}
