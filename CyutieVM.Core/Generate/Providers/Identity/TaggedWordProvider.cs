using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Identity;

/// <summary>Tags a value to tell a host object from a location and stores a type's key in an instance.</summary>
internal sealed partial class TaggedWordProvider : IIdentityForm
{
    public const string Name = "tagged-word";

    private const string WordMark = "a-mark-in-the-word";
    private const string InstanceKey = "a-key-the-instance-keeps";

    private const string MarkedPlace = "marked-place";

    private const string ReferenceFold = "reference-fold";

    private const ulong Domain = 0x54_41_47_47_45_44_57_44UL;

    private const int PlaceSpan = 6;

    private const int LeastReserved = 1;

    private const int ReservedSpan = 3;

    private const int Walked = 8;

    private const int LeastTypeBits = 5;

    private const int TypeBitSpan = 3;

    private static readonly MeaningType Word = Identities.Word;

    public Requirement Requirement => Requirement.Identity;

    public string Form => Name;

    public IReadOnlyCollection<string> Capabilities { get; } = [Identities.DistinguishesReferences];
    /// <inheritdoc />
    public bool EmitsPerSlot => false;

    public IReadOnlyCollection<ENodeOp> PricedOperations { get; } = [ENodeOp.CastCheck];

    public IReadOnlyList<FormNeed> Requires { get; } =
        [new FormNeed(Requirement.ExtentAndLifetime, Identities.ExtentGrant)];

    public FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, Domain);
        var floor = Identities.FloorPlaces(Identities.PastEveryLocation(chosenSoFar));
        var place = Math.Min(floor + (int)(words.Next() % PlaceSpan), Identities.MostPlaces);
        if (floor > Identities.MostPlaces)
            throw new FormCompositionException(
                $"The Identity form '{Name}' marks a stored value at bit {floor} or above. The chosen Store form has "
                + $"locations that reach too high for a mark within {Identities.MostPlaces}.");

        var reserved = LeastReserved + (long)(words.Next() % ReservedSpan);

        var parameters = FormParameters.None
            .WithChoice(Identities.HostReferenceDecided, WordMark)
            .WithChoice(Identities.OneTypeDecided, InstanceKey)
            .WithNumber(Identities.FloorBits, floor)
            .WithNumber(MarkedPlace, place)
            .WithNumber(ReferenceFold, (long)(words.Next() & (ulong)Identities.Masked(place)))
            .WithNumber(Identities.ReferenceCount, Identities.Masked(place))
            .WithNumber(
                Identities.TypeCount,
                Identities.TypeKeys(chosenSoFar.Set, LeastTypeBits + (int)(words.Next() % TypeBitSpan)))
            .WithNumber(Identities.TypeKeySpread, (long)(words.Next() | 1UL))
            .WithNumber(Identities.TypeKeyFirst, (long)(words.Next() | 1UL))
            .WithNumber(Identities.TypeKeySecond, (long)(words.Next() | 1UL))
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
        var folded = (reference ^ parameters.Number(ReferenceFold)) & Identities.Masked(place);

        return folded | (1L << (int)place);
    }

    public long HostObjectOf(long word, FormParameters parameters)
    {
        if (word == Identities.Nothing) return Identities.Nothing;

        return (word & Identities.Masked(parameters.Number(MarkedPlace))) ^ parameters.Number(ReferenceFold);
    }

    /// <summary>Determines whether any bit at or above the floor is set. No location of the engine has one.</summary>
    public bool IsHostObject(long word, FormParameters parameters)
    {
        return unchecked((ulong)word) >> (int)parameters.Number(Identities.FloorBits) != 0;
    }

    public long KeyOf(int type, FormParameters parameters)
    {
        AssertType(type, parameters);
        var mixed = unchecked((ulong)type * (ulong)parameters.Number(Identities.TypeKeySpread))
                    ^ (ulong)parameters.Number(Identities.TypeKeyFirst);

        mixed ^= mixed >> 29;
        mixed = unchecked(mixed * (ulong)parameters.Number(Identities.TypeKeySecond));
        mixed ^= mixed >> 32;

        return unchecked((long)(mixed | 1UL));
    }

    public long TagFor(int type, FormParameters parameters)
    {
        return KeyOf(type, parameters);
    }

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
        return Identities.WriteDistinction(distinguishes, question, target, Name);
    }

    private static void AssertHostObject(long reference, FormParameters parameters)
    {
        if (reference >= 1 && reference <= parameters.Number(Identities.ReferenceCount)) return;

        throw new EmissionException(
            $"The Identity form '{Name}' distinguishes {parameters.Number(Identities.ReferenceCount)} host objects but "
            + $"{reference} is not one of them.");
    }

    private static void AssertType(int type, FormParameters parameters)
    {
        if (type >= 0 && type < parameters.Number(Identities.TypeCount)) return;

        throw new EmissionException(
            $"The Identity form '{Name}' distinguishes {parameters.Number(Identities.TypeCount)} types but {type} is "
            + "not one of them.");
    }

    private static int Cost(FormParameters parameters)
    {
        return Identities.DistinctionCost
               + Identities.ComparesCost
               + (parameters.Number(Identities.TagOffset) == 0 ? 0 : Identities.SpendCount);
    }
}
