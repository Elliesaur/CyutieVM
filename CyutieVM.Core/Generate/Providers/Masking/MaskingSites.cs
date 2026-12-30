using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Emit.Masked;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Masking;

/// <summary>Names what every Masking form publishes and the classes a relation covers.</summary>
internal static class MaskingSites
{
    /// <summary>
    /// The name under which a form above requests a relation at a site from a form of this requirement.
    /// </summary>
    public const string InvertibleRelation = "invertible-per-site";

    /// <summary>The lifetime classes a relation covers with one bit per class.</summary>
    public const string CoveredClasses = "covered-classes";

    /// <summary>
    /// The constant XORed into every value before any mask. It keeps a stored word and its mask from combining into the
    /// value. All storages of a form share it.
    /// </summary>
    public const string StoredConstant = "stored-constant";

    public const string DerivationDomain = "derivation-domain";

    public const string DerivesWords = "derives-words";

    public const string DerivedRunCapability = "holds-derived-words";

    public const string OpensDerived = "opens-derived-words";

    public const string StoredKeysCapability = "holds-the-carried-keys";

    /// <summary>Gets the classes a run's value may key. A run writes every location of these classes itself.</summary>
    public static IReadOnlyList<LifetimeClass> RunKeyed { get; } = [LifetimeClass.Temporary, LifetimeClass.Activation];

    public const string DerivedRun = "derivedWords";

    /// <summary>The name of the run containing the keys that rotate stored values.</summary>
    public const string StoredLocation = "storedKeys";

    private const string OpensRoutine = "opensDerivedWords";

    private const int Classes = 4;

    public static IReadOnlyList<LifetimeClass> Covered { get; } = StoredClasses.Every;

    public static MeaningType Word => WordMasks.Word;

    public static IReadOnlyList<ulong> Positions { get; } =
        [0UL, 1UL, 2UL, 3UL, 4UL, 5UL, 6UL, 7UL, 64UL, 4095UL, 65535UL];

    public static long Coverage()
    {
        var bits = 0L;
        foreach (var lifetime in Covered) bits |= 1L << (int)StoredClasses.Ordinal(lifetime);

        return bits;
    }

    public static bool Covers(LifetimeClass lifetime, FormParameters parameters)
    {
        return (parameters.Number(CoveredClasses) & (1L << (int)StoredClasses.Ordinal(lifetime))) != 0;
    }

    public static ApiMethod Derivation(EngineBuild build)
    {
        return build.ApiOf(Requirement.Seed).EntryFor(DerivesWords);
    }

    public static ValuePlacement PlacementAt(LifetimeClass lifetime, ulong position)
    {
        var value = lifetime is LifetimeClass.Constant
            ? new MeaningValue(0, Word, 0)
            : new MeaningValue(0, lifetime, Word);

        return new ValuePlacement(value, StoredClasses.Named(lifetime), position);
    }

    /// <summary>Throws if no provider implements the Masking form a description chose.</summary>
    public static IMaskingForm MaskingOf(FormDescription description)
    {
        var chosen = description.Of(Requirement.Masking);

        return FormCatalog.ProviderOf(chosen) as IMaskingForm
               ?? throw new FormCompositionException(
                   $"The Masking form '{chosen.Form}' declares no relation. A location would hold every value "
                   + "unmasked.");
    }

    public static SiteRelation RelationOf(EngineBuild build)
    {
        if (!build.ApiOf(Requirement.Masking).Writes(InvertibleRelation))
            throw new EmissionException(
                $"The chosen Masking form publishes '{InvertibleRelation}' as something other than what it writes into "
                + "its callers. An artifact of it would have a member that returns what a value means.");

        var chosen = build.Description.Of(Requirement.Masking);
        var api = build.ApiOf(Requirement.Masking);
        var held = DerivedWords.FromRuns(
            api.StateFor(DerivedRunCapability), api.HasStates(StoredKeysCapability) ? api.GetStates(StoredKeysCapability) : []);

        return new SiteRelation(MaskingOf(build.Description), held, chosen.Parameters, build.Description);
    }

    public static EngineApi WriteDerivedValues(
        IEngineTarget target, EngineBuild build, IMaskingForm form, FormParameters parameters)
    {
        var storages = RelationStorages.Of(parameters);
        var derived = DerivedWords.Declare(target, storages);
        var runWord = target.IsRunKeyed && form.RunKeyedSlots(parameters).Count > 0 ? RunWord.Declare(target) : null;
        var carrying = target.RunByClr
            ? derived.WriteStoredKeys(
                target, form, RelationStorages.Parameters(form, parameters, 0, build.Description))
            : ((ApiMethod Initializes, ApiState Guard)?)null;

        var opens = target.DeclareRoutine(OpensRoutine, null, []);
        target.Begin(opens);
        var run = runWord is null
            ? null
            : target.Call(runWord, [])
              ?? throw new EmissionException("The value of the run is an integer and the host call returned none.");

        for (var storage = 0; storage < storages; storage++)
        {
            var held = RelationStorages.Parameters(form, parameters, storage, build.Description);
            derived.At(storage).Fill(target, Derivation(build), form, held, run);
        }

        if (carrying is var (initializes, guard)) target.Once(guard, initializes);

        target.Return(null);
        target.End();

        var seam = EngineApi.Empty
            .Writing(InvertibleRelation)
            .Holding(DerivedRunCapability, derived.State)
            .Exposing(OpensDerived, opens);

        return derived.Stored.Count > 0 ? seam.Holding(StoredKeysCapability, derived.Stored) : seam;
    }

    /// <summary>Writes the value chosen for the covered class that a value refers to.</summary>
    public static MeaningValue PerClass(
        IEngineTarget target,
        MeaningValue classWord,
        IReadOnlyDictionary<LifetimeClass, Func<MeaningValue>> stated,
        FormParameters parameters,
        LifetimeClass? only = null)
    {
        foreach (var lifetime in Covered)
        {
            if (!Covers(lifetime, parameters))
                throw new EmissionException(
                    $"This relation covers no value of the {StoredClasses.Named(lifetime)} class but a Store form has "
                    + "a location of every class.");

            if (!stated.ContainsKey(lifetime))
                throw new EmissionException(
                    $"This relation covers the {StoredClasses.Named(lifetime)} class and declares no value for "
                    + "it.");
        }

        if (only is { } named) return stated[named]();

        if (Covered.Count != Classes)
            throw new EmissionException(
                $"A relation selects among {Classes} classes and a Store form has {Covered.Count}.");

        for (var at = 0; at < Classes; at++)
            if (StoredClasses.Ordinal(Covered[at]) != at)
                throw new EmissionException("A relation selects among classes named by the ordinals 0 to 3.");

        var low = WordMasks.Negated(target, WordMasks.Both(target, classWord, target.Constant(Word, 1)));
        var high = WordMasks.Negated(
            target,
            WordMasks.Both(
                target,
                target.Compute(MeaningEffect.ShiftRight, Word, [classWord, target.Constant(Word, 1)]),
                target.Constant(Word, 1)));

        var notLow = WordMasks.Not(target, low);
        var notHigh = WordMasks.Not(target, high);
        var first = Choose(target, stated[Covered[0]](), notLow, stated[Covered[1]](), low);
        var second = Choose(target, stated[Covered[2]](), notLow, stated[Covered[3]](), low);

        return Choose(target, first, notHigh, second, high);
    }

    /// <summary>
    /// Applies the first mask to a value with an exclusive or. A value already stored for a routine includes the form's
    /// constant and is passed with its key.
    /// </summary>
    public static MeaningValue Mask(
        IEngineTarget target, MeaningValue word, MeaningValue by, FormParameters parameters, MeaningValue? storedUnder)
    {
        if (storedUnder is not null)
            return target.Compute(
                MeaningEffect.Xor, Word, [word, target.Compute(MeaningEffect.Xor, Word, [by, storedUnder])]);

        var constant = parameters.Number(StoredConstant);
        if (target.PartsOf(word) is not { Mask: { } mask, Code.Offsets: false } parts)
            return target.Compute(
                MeaningEffect.Xor,
                Word,
                [target.Compute(MeaningEffect.Xor, Word, [word, target.Constant(Word, constant)]), by]);

        // The new mask goes on before the old one comes off to keep the plain value from appearing. The compiler
        // combines the constants for the same reason.
        var folded = target.Compute(
            MeaningEffect.Xor,
            Word,
            [by, target.Constant(Word, constant ^ unchecked((long)parts.Code.Constant))]);

        return target.Compute(
            MeaningEffect.Xor, Word, [target.Compute(MeaningEffect.Xor, Word, [parts.Masked, folded]), mask]);
    }

    /// <summary>
    /// Writes the value of a masked word as the last unmasking step. It stays stored for a routine if a key is given.
    /// </summary>
    public static MeaningValue Unmask(
        IEngineTarget target, MeaningValue word, MeaningValue by, FormParameters parameters, MeaningValue? storedUnder)
    {
        return storedUnder is null
            ? target.Split(word, by, new ValueCode(unchecked((ulong)parameters.Number(StoredConstant))))
            : target.Compute(
                MeaningEffect.Xor, Word, [word, target.Compute(MeaningEffect.Xor, Word, [by, storedUnder])]);
    }

    private static MeaningValue Choose(
        IEngineTarget target, MeaningValue first, MeaningValue firstMask, MeaningValue second, MeaningValue secondMask)
    {
        return WordMasks.Either(
            target, WordMasks.Both(target, first, firstMask), WordMasks.Both(target, second, secondMask));
    }
}
