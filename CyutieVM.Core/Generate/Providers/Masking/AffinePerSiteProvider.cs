using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Masking;

/// <summary>
/// Stores a value multiplied by an odd value and combined with a value determined by the site alone.
/// </summary>
internal sealed partial class AffinePerSiteProvider : IMaskingForm
{
    public const string Name = "affine-per-site";

    private const string Relation = "relation";

    private const string Affine = "multiply-then-carry";

    private const string Algebra = "algebra";

    private const string Stepped = "stepped";
    private const string Plain = "plain";
    private const string ClassShift = "class-shift";
    private const string OffsetShift = "offset-shift";
    private const string StrideShift = "stride-shift";
    private const string FactorShift = "factor-shift";

    private const string Ordinal = "derivation-ordinal";

    private const int OffsetAt = 0;

    private const int StrideAt = 1;
    private const int FactorAt = 2;
    private const int ReciprocalAt = 3;
    private const int SetWords = 4;

    private const int Sets = 2;

    private const int HoistedCount = Sets * SetWords;

    private const long BuildSlot = 0;

    private const long RunSlot = 1;

    private const ulong OffsetWhich = 1;

    private const ulong StrideWhich = 2;

    private const ulong FactorWhich = 3;

    private const int MixedAt = 40;

    private const int MixedBy = 29;

    private const long Doublings = 5;

    private const int LeastClassShift = 32;

    private const int ClassSpan = 16;

    private const int LeastWordShift = 17;

    private const int WordSpan = 15;

    private const int LeastStrideShift = 1;

    private const int StrideSpan = 15;

    private const int OrdinalSpan = 251;

    private const ulong Domain = 0x41_46_46_49_4E_45_53_49UL;

    private static readonly MeaningType Word = WordMasks.Word;

    private static readonly IReadOnlyList<int> MaskingWords = [OffsetAt, StrideAt, FactorAt];

    private static readonly IReadOnlyList<int> UnmaskedWords = [OffsetAt, StrideAt, ReciprocalAt];

    public Requirement Requirement => Requirement.Masking;

    public string Form => Name;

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

    public FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, Domain);
        var parameters = FormParameters.None
            .WithChoice(Relation, Affine)
            .WithChoice(Algebra, (words.Next() & 1UL) == 0 ? Stepped : Plain)
            .WithNumber(MaskingSites.CoveredClasses, MaskingSites.Coverage())
            .WithNumber(MaskingSites.StoredConstant, unchecked((long)words.Next()))
            .WithNumber(MaskingSites.DerivationDomain, unchecked((long)words.Next()))
            .WithNumber(Ordinal, 1 + (long)(words.Next() % OrdinalSpan))
            .WithNumber(ClassShift, LeastClassShift + (long)(words.Next() % ClassSpan))
            .WithNumber(OffsetShift, LeastWordShift + (long)(words.Next() % WordSpan))
            .WithNumber(StrideShift, LeastStrideShift + (long)(words.Next() % StrideSpan))
            .WithNumber(FactorShift, LeastWordShift + (long)(words.Next() % WordSpan))
            .WithNumber(RelationStorages.Count, RelationStorages.Chosen(words, chosenSoFar));

        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters);
    }

    public IReadOnlyList<(long Slot, long Ordinal)> GetRelationValues(FormParameters parameters)
    {
        return [(BuildSlot, parameters.Number(Ordinal)), (RunSlot, parameters.Number(Ordinal))];
    }

    public IReadOnlyList<long> RunKeyedSlots(FormParameters parameters)
    {
        return [RunSlot];
    }

    public bool RunKeys(LifetimeClass lifetime, FormParameters parameters)
    {
        return MaskingSites.RunKeyed.Contains(lifetime);
    }

    public int Hoists(FormParameters parameters)
    {
        return HoistedCount;
    }

    public bool Covers(LifetimeClass lifetime, FormParameters parameters)
    {
        return MaskingSites.Covers(lifetime, parameters);
    }

    public long Mask(long meant, ValuePlacement at, SeedWords words, FormParameters parameters)
    {
        var under = meant ^ parameters.Number(MaskingSites.StoredConstant);

        return Related(under, at, Basis(words, parameters), parameters);
    }

    public long Unmask(long stored, ValuePlacement at, SeedWords words, FormParameters parameters)
    {
        var under = Unrelated(stored, at, Basis(words, parameters), parameters);

        return under ^ parameters.Number(MaskingSites.StoredConstant);
    }

    private static ulong Basis(SeedWords words, FormParameters parameters)
    {
        return words.Of(
            unchecked((ulong)parameters.Number(MaskingSites.DerivationDomain)),
            (int)parameters.Number(Ordinal));
    }

    private static long Related(long meant, ValuePlacement at, ulong basis, FormParameters parameters)
    {
        if (!MaskingSites.Covers(at.Value.Lifetime, parameters)) return meant;

        var carried = SiteTerm(at, basis, parameters);
        var product = unchecked(
            ((ulong)meant ^ Translating(carried)) * Factor(basis, parameters));

        return unchecked((long)(Stepping(parameters)
            ? (product ^ carried) - carried
            : (product + carried) ^ carried));
    }

    private static long Unrelated(long stored, ValuePlacement at, ulong basis, FormParameters parameters)
    {
        if (!MaskingSites.Covers(at.Value.Lifetime, parameters)) return stored;

        var carried = SiteTerm(at, basis, parameters);
        var product = Stepping(parameters)
            ? unchecked((ulong)stored + carried) ^ carried
            : unchecked(((ulong)stored ^ carried) - carried);

        return unchecked(
            (long)((product * Reciprocal(Factor(basis, parameters))) ^ Translating(carried)));
    }

    private static ulong Site(ValuePlacement at, FormParameters parameters)
    {
        return ((ulong)StoredClasses.Ordinal(at.Value.Lifetime) << (int)parameters.Number(ClassShift))
               ^ at.Word();
    }

    private static ulong SiteTerm(ValuePlacement at, ulong basis, FormParameters parameters)
    {
        return Offset(basis, parameters) ^ unchecked(Site(at, parameters) * Stride(basis, parameters));
    }

    private static ulong Offset(ulong basis, FormParameters parameters)
    {
        return Mixed(basis, OffsetWhich, (int)parameters.Number(OffsetShift));
    }

    private static ulong Mixed(ulong basis, ulong which, int shift)
    {
        var multiplier = (basis ^ (which << MixedAt)) | 1UL;
        var mixed = unchecked(basis + (which * multiplier));
        mixed = unchecked((mixed ^ (mixed >> shift)) * multiplier);

        return mixed ^ (mixed >> MixedBy);
    }

    private static ulong Stride(ulong basis, FormParameters parameters)
    {
        return Mixed(basis, StrideWhich, (int)parameters.Number(StrideShift)) | 1UL;
    }

    private static IReadOnlyList<int> SetIndexes(LifetimeClass lifetime, IReadOnlyList<int> words)
    {
        var from = MaskingSites.RunKeyed.Contains(lifetime) ? SetWords : 0;

        return [.. words.Select(word => from + word)];
    }

    private static ulong Translating(ulong carried)
    {
        return carried | 1UL;
    }

    private static ulong Factor(ulong basis, FormParameters parameters)
    {
        return Mixed(basis, FactorWhich, (int)parameters.Number(FactorShift)) | 1UL;
    }

    private static ulong Reciprocal(ulong factor)
    {
        var undoes = factor;
        for (var doubling = 0L; doubling < Doublings; doubling++)
            undoes = unchecked(undoes * (2UL - factor * undoes));

        return undoes;
    }

    private static bool Stepping(FormParameters parameters)
    {
        return string.Equals(parameters.Choice(Algebra), Stepped, StringComparison.Ordinal);
    }
}
