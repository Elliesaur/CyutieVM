using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Masking;

/// <summary>
///     A Masking form with one key per location: a derived value of the class XORed with the scattered position.
/// </summary>
internal abstract class SiteKeyedProvider : IMaskingForm
{
    protected const string Relation = "relation";
    protected const string NearScatter = "near-scatter";
    protected const string FarScatter = "far-scatter";

    protected static readonly MeaningType Word = WordMasks.Word;

    public Requirement Requirement => Requirement.Masking;

    public abstract string Form { get; }

    public IReadOnlyCollection<string> Capabilities { get; } =
        [
            MaskingSites.InvertibleRelation, MaskingSites.DerivedRunCapability, MaskingSites.OpensDerived,
            MaskingSites.StoredKeysCapability
        ];

    /// <inheritdoc />
    public bool EmitsPerSlot => false;

    public IReadOnlyCollection<ENodeOp> PricedOperations { get; } = [];

    public IReadOnlyList<FormNeed> Requires { get; } =
        [new FormNeed(Requirement.Seed, MaskingSites.DerivesWords)];

    /// <summary>Gets the classes whose masks fold the value of the run.</summary>
    protected virtual IReadOnlyList<LifetimeClass> RunKeyedClasses => MaskingSites.RunKeyed;

    public abstract FormChoice Choose(ulong seed, FormDescription chosenSoFar);

    public IReadOnlyList<(long Slot, long Ordinal)> GetRelationValues(FormParameters parameters)
    {
        return
        [
            .. StoredClasses.Every.Select(
                lifetime => (StoredClasses.Ordinal(lifetime), StoredClasses.Ordinal(lifetime)))
        ];
    }

    public bool Covers(LifetimeClass lifetime, FormParameters parameters)
    {
        return MaskingSites.Covers(lifetime, parameters);
    }

    public virtual bool Recoats => false;

    public IReadOnlyList<long> RunKeyedSlots(FormParameters parameters)
    {
        return [.. RunKeyedClasses.Select(StoredClasses.Ordinal)];
    }

    public bool RunKeys(LifetimeClass lifetime, FormParameters parameters)
    {
        return RunKeyedClasses.Contains(lifetime);
    }

    public long Mask(long meant, ValuePlacement at, SeedWords words, FormParameters parameters)
    {
        var under = unchecked((ulong)(meant ^ parameters.Number(MaskingSites.StoredConstant)));

        return Covers(at.Value.Lifetime, parameters)
            ? unchecked((long)Relate(under, at.Value.Lifetime, Basis(words, at, parameters), parameters))
            : unchecked((long)under);
    }

    public long Unmask(long stored, ValuePlacement at, SeedWords words, FormParameters parameters)
    {
        var under = Covers(at.Value.Lifetime, parameters)
            ? Unrelate(unchecked((ulong)stored), at.Value.Lifetime, Basis(words, at, parameters), parameters)
            : unchecked((ulong)stored);

        return unchecked((long)under) ^ parameters.Number(MaskingSites.StoredConstant);
    }

    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        build.Publish(Requirement.Masking, MaskingSites.WriteDerivedValues(target, build, this, parameters));
    }

    public MeaningValue WriteMasking(
        IEngineTarget target,
        DerivedWords derived,
        MeaningValue classWord,
        MeaningValue position,
        MeaningValue meant,
        FormParameters parameters,
        MeaningValue? turnedBy = null)
    {
        var basis = WriteBasis(target, derived, classWord, position, parameters);

        return MaskingSites.PerClass(
            target, classWord, WriteRelate(target, basis, meant, parameters, turnedBy), parameters);
    }

    public MeaningValue WriteMaskingAs(
        IEngineTarget target,
        DerivedWords derived,
        LifetimeClass lifetime,
        MeaningValue position,
        MeaningValue meant,
        FormParameters parameters,
        MeaningValue? turnedBy = null)
    {
        var classWord = target.Constant(Word, StoredClasses.Ordinal(lifetime));
        var basis = WriteBasis(target, derived, classWord, position, parameters);

        return MaskingSites.PerClass(
            target, classWord, WriteRelate(target, basis, meant, parameters, turnedBy), parameters, lifetime);
    }

    public MeaningValue WriteUnmaskedValue(
        IEngineTarget target,
        DerivedWords derived,
        MeaningValue classWord,
        MeaningValue position,
        MeaningValue stored,
        FormParameters parameters,
        MeaningValue? turnedBy = null)
    {
        var basis = WriteBasis(target, derived, classWord, position, parameters);

        return MaskingSites.PerClass(
            target, classWord, WriteUnrelate(target, basis, stored, parameters, turnedBy), parameters);
    }

    public MeaningValue WriteUnmaskedValueAs(
        IEngineTarget target,
        DerivedWords derived,
        LifetimeClass lifetime,
        MeaningValue position,
        MeaningValue stored,
        FormParameters parameters,
        MeaningValue? turnedBy = null)
    {
        var classWord = target.Constant(Word, StoredClasses.Ordinal(lifetime));
        var basis = WriteBasis(target, derived, classWord, position, parameters);

        return MaskingSites.PerClass(
            target, classWord, WriteUnrelate(target, basis, stored, parameters, turnedBy), parameters, lifetime);
    }

    /// <summary>Returns the word stored for a value at the location with the key <paramref name="basis" />.</summary>
    protected abstract ulong Relate(ulong meant, LifetimeClass lifetime, ulong basis, FormParameters parameters);

    /// <summary>Takes back <see cref="Relate" />.</summary>
    protected abstract ulong Unrelate(ulong stored, LifetimeClass lifetime, ulong basis, FormParameters parameters);

    /// <summary>Returns what writes the code of <see cref="Relate" /> for each class.</summary>
    protected abstract IReadOnlyDictionary<LifetimeClass, Func<MeaningValue>> WriteRelate(
        IEngineTarget target,
        MeaningValue basis,
        MeaningValue meant,
        FormParameters parameters,
        MeaningValue? turnedBy);

    /// <summary>Returns what writes the code of <see cref="Unrelate" /> for each class.</summary>
    protected abstract IReadOnlyDictionary<LifetimeClass, Func<MeaningValue>> WriteUnrelate(
        IEngineTarget target,
        MeaningValue basis,
        MeaningValue stored,
        FormParameters parameters,
        MeaningValue? turnedBy);

    protected FormChoice Chosen(FormParameters parameters)
    {
        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters);
    }

    protected EmissionException NoRelation(LifetimeClass lifetime)
    {
        return new EmissionException(
            $"The Masking form '{Form}' covers the {StoredClasses.Named(lifetime)} class and declares no relation for "
            + "it.");
    }

    protected static MeaningValue Compute(
        IEngineTarget target, MeaningEffect effect, MeaningValue left, MeaningValue right)
    {
        return target.Compute(effect, Word, [left, right]);
    }

    private static ulong Basis(SeedWords words, ValuePlacement at, FormParameters parameters)
    {
        var derived = words.Of(
            unchecked((ulong)parameters.Number(MaskingSites.DerivationDomain)),
            (int)StoredClasses.Ordinal(at.Value.Lifetime));
        var position = at.Word();

        return derived ^ position
                       ^ (position << (int)parameters.Number(NearScatter))
                       ^ (position << (int)parameters.Number(FarScatter));
    }

    private static MeaningValue WriteBasis(
        IEngineTarget target,
        DerivedWords derived,
        MeaningValue classWord,
        MeaningValue position,
        FormParameters parameters)
    {
        var word = derived.Of(target, parameters.Number(MaskingSites.DerivationDomain), classWord, classWord);
        var near = Shifted(NearScatter);
        var far = Shifted(FarScatter);
        var scattered = Compute(target, MeaningEffect.Xor, position, Compute(target, MeaningEffect.Xor, near, far));

        return Compute(target, MeaningEffect.Xor, word, scattered);

        MeaningValue Shifted(string by)
        {
            return Compute(target, MeaningEffect.ShiftLeft, position, target.Constant(Word, parameters.Number(by)));
        }
    }
}
