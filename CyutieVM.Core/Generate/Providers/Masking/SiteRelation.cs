using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Masking;

/// <summary>
/// Writes the relation of the chosen Masking form into the open body of the code that keeps a location.
/// </summary>
internal sealed class SiteRelation
{
    private readonly FormParameters _chosen;
    private readonly DerivedWords _first;
    private readonly FormDescription? _description;

    public SiteRelation(
        IMaskingForm form, DerivedWords derived, FormParameters parameters, FormDescription? description = null)
        : this(form, derived, parameters, parameters, derived, description)
    {
    }

    private SiteRelation(
        IMaskingForm form,
        DerivedWords derived,
        FormParameters parameters,
        FormParameters chosen,
        DerivedWords first,
        FormDescription? description)
    {
        Form = form;
        Derived = derived;
        Parameters = parameters;
        _chosen = chosen;
        _first = first;
        _description = description;
    }

    public IMaskingForm Form { get; }

    public DerivedWords Derived { get; }

    public FormParameters Parameters { get; }

    public MeaningValue Masking(
        IEngineTarget target,
        MeaningValue classWord,
        MeaningValue position,
        MeaningValue meant,
        MeaningValue? turnedBy = null)
    {
        return Form.WriteMasking(target, Derived, classWord, position, meant, Parameters, turnedBy);
    }

    public MeaningValue MaskingAs(
        IEngineTarget target,
        LifetimeClass lifetime,
        MeaningValue position,
        MeaningValue meant,
        MeaningValue? turnedBy = null)
    {
        return Form.WriteMaskingAs(target, Derived, lifetime, position, meant, Parameters, turnedBy);
    }

    public MeaningValue UnmaskedValue(
        IEngineTarget target,
        MeaningValue classWord,
        MeaningValue position,
        MeaningValue stored,
        MeaningValue? turnedBy = null)
    {
        return Form.WriteUnmaskedValue(target, Derived, classWord, position, stored, Parameters, turnedBy);
    }

    public MeaningValue UnmaskedValueAs(
        IEngineTarget target,
        LifetimeClass lifetime,
        MeaningValue position,
        MeaningValue stored,
        MeaningValue? turnedBy = null)
    {
        return Form.WriteUnmaskedValueAs(target, Derived, lifetime, position, stored, Parameters, turnedBy);
    }

    public SiteRelation Of(int storage)
    {
        if (storage == 0) return this;

        var description = _description
                          ?? throw new EmissionException("This relation has one storage and another was requested.");

        return new SiteRelation(
            Form,
            _first.At(storage),
            RelationStorages.Parameters(Form, _chosen, storage, description),
            _chosen,
            _first,
            description);
    }
}
