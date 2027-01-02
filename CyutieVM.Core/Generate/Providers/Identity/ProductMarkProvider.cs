using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Protection.Mba;

namespace CyutieVM.Core.Generate.Providers.Identity;

/// <summary>Marks a host object by multiplying its number. A form above it decides what an instance stores.</summary>
internal abstract partial class ProductMarkProvider : IIdentityForm
{
    private const string ProductMark = "a-mark-over-a-product";

    private const string MarkedPlace = "marked-place";

    private const string ReferenceFactor = "reference-factor";

    private const string ReferenceInverse = "reference-inverse";

    private const int PlaceSpan = 6;

    private const int LeastReserved = 1;

    private const int ReservedSpan = 3;

    private const int Walked = 8;

    private const int LeastTypeBits = 5;

    private const int TypeBitSpan = 3;

    protected static readonly MeaningType Word = Identities.Word;

    public Requirement Requirement => Requirement.Identity;

    public abstract string Form { get; }

    public IReadOnlyCollection<string> Capabilities { get; } = [Identities.DistinguishesReferences];

    /// <inheritdoc />
    public bool EmitsPerSlot => false;

    public IReadOnlyCollection<ENodeOp> PricedOperations { get; } = [ENodeOp.CastCheck];

    public IReadOnlyList<FormNeed> Requires { get; } =
        [new FormNeed(Requirement.ExtentAndLifetime, Identities.ExtentGrant)];

    protected abstract ulong Domain { get; }

    /// <summary>Gets how the form decides one type.</summary>
    protected abstract string TypeDecided { get; }

    /// <summary>Gets what undoing the stored value costs before it is compared.</summary>
    protected abstract int UndoingCost { get; }

    public FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, Domain);
        var floor = Identities.FloorPlaces(Identities.PastEveryLocation(chosenSoFar));
        var place = Math.Min(floor + (int)(words.Next() % PlaceSpan), Identities.MostPlaces);
        if (floor > Identities.MostPlaces)
            throw new FormCompositionException(
                $"The Identity form '{Form}' marks a stored value at bit {floor} or above. The chosen Store form has "
                + $"locations that reach too high for a mark within {Identities.MostPlaces}.");

        var reserved = LeastReserved + (long)(words.Next() % ReservedSpan);
        var factor = words.Next() | 1UL;

        var parameters = FormParameters.None
            .WithChoice(Identities.HostReferenceDecided, ProductMark)
            .WithChoice(Identities.OneTypeDecided, TypeDecided)
            .WithNumber(Identities.FloorBits, floor)
            .WithNumber(MarkedPlace, place)
            .WithNumber(ReferenceFactor, unchecked((long)factor))
            .WithNumber(ReferenceInverse, unchecked((long)ZMod64.Inverse(factor)))
            .WithNumber(Identities.ReferenceCount, Identities.Masked(place));

        parameters = WithTypeNumbers(parameters, words, chosenSoFar.Set)
            .WithNumber(Identities.ReservedPlaces, reserved)
            .WithNumber(Identities.TagOffset, (long)(words.Next() % (ulong)reserved))
            .WithNumber(Identities.SlotOrigin, 1 + (long)(words.Next() % (Walked - 1)))
            .WithNumber(Identities.SlotReversed, (long)(words.Next() & 1UL));

        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters);
    }

    /// <summary>Prices a type question as the call, the result, the comparison and reaching the value.</summary>
    public IReadOnlyDictionary<ENodeOp, int> CostOf(FormParameters parameters)
    {
        return new Dictionary<ENodeOp, int> { [ENodeOp.CastCheck] = Cost(parameters) };
    }

    public int CountHostObjects(FormParameters parameters)
    {
        return (int)parameters.Number(Identities.ReferenceCount);
    }

    public int CountTypes(FormParameters parameters)
    {
        return (int)parameters.Number(Identities.TypeCount);
    }

    public long Holding(long reference, FormParameters parameters)
    {
        if (reference == Identities.Nothing) return Identities.Nothing;

        AssertHostObject(reference, parameters);
        var place = parameters.Number(MarkedPlace);
        var multiplied = unchecked(reference * parameters.Number(ReferenceFactor)) & Identities.Masked(place);

        return multiplied | (1L << (int)place);
    }

    public long HostObjectOf(long word, FormParameters parameters)
    {
        if (word == Identities.Nothing) return Identities.Nothing;

        var masked = Identities.Masked(parameters.Number(MarkedPlace));

        return unchecked((word & masked) * parameters.Number(ReferenceInverse)) & masked;
    }

    /// <summary>Determines whether any bit at or above the floor is set. No location of the engine has one.</summary>
    public bool IsHostObject(long word, FormParameters parameters)
    {
        return unchecked((ulong)word) >> (int)parameters.Number(Identities.FloorBits) != 0;
    }

    public abstract long KeyOf(int type, FormParameters parameters);

    public abstract long TagFor(int type, FormParameters parameters);

    public long TagAt(FormParameters parameters)
    {
        return parameters.Number(Identities.TagOffset);
    }

    public long SlotAt(int slot, int slots, FormParameters parameters)
    {
        return parameters.Number(Identities.ReservedPlaces)
               + Identities.WalkedTo(
                   slot,
                   slots,
                   parameters.Number(Identities.SlotOrigin),
                   parameters.Number(Identities.SlotReversed) != 0);
    }

    public int Header(int slots, FormParameters parameters)
    {
        if (slots < 0)
            throw new ArgumentOutOfRangeException(
                nameof(slots), slots, "The number of dispatch targets of a type cannot be negative.");

        return (int)parameters.Number(Identities.ReservedPlaces) + slots;
    }

    public MeaningValue WriteDistinguish(
        IReadOnlyList<ApiMethod> distinguishes,
        MeaningOp question,
        IEngineTarget target,
        FormParameters parameters)
    {
        return Identities.WriteDistinction(distinguishes, question, target, Form);
    }

    /// <summary>Draws the numbers the stored value of a type is made from.</summary>
    protected abstract FormParameters WithTypeNumbers(
        FormParameters parameters, WordStream words, RequirementSet set);

    protected static long TypeCountFor(WordStream words, RequirementSet set)
    {
        return Identities.TypeKeys(set, LeastTypeBits + (int)(words.Next() % TypeBitSpan));
    }

    private void AssertHostObject(long reference, FormParameters parameters)
    {
        if (reference >= 1 && reference <= parameters.Number(Identities.ReferenceCount)) return;

        throw new EmissionException(
            $"The Identity form '{Form}' distinguishes {parameters.Number(Identities.ReferenceCount)} host objects but "
            + $"{reference} is not one of them.");
    }

    private int Cost(FormParameters parameters)
    {
        return Identities.DistinctionCost
               + Identities.ComparesCost
               + UndoingCost
               + (parameters.Number(Identities.TagOffset) == 0 ? 0 : Identities.SpendCount);
    }
}
