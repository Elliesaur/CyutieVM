using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.ExtentAndLifetime;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Identity;

/// <summary>
/// Gives every reference a place in its own extent. The extent containing a value then tells what it is.
/// </summary>
internal sealed partial class OwnExtentProvider : IIdentityForm, IClaimsRun
{
    public const string Name = "own-extent";

    private const string ExtentChoice = "which-extent-holds-it";
    private const string ExtentKey = "a-key-the-extent-holds";

    private const string KeyRun = "key-run-from";

    private const string NamePlaces = "name-places";

    private const string NameFold = "name-fold";

    private const string NameRotation = "name-turn";

    private const string TypePlaceStep = "type-place-step";

    private const string TypePlaceOrigin = "type-place-origin";

    private const string KeysFlag = "identityKeysLaid";
    private const string StoreKeysRoutine = "identityLaysTheKeys";

    private const string StoreKeysOnceRoutine = "identityLaysTheKeysOnce";

    private const string StoreKeysPieceRoutine = "identityLaysKeysFrom";
    private const string PlaceOfRoutine = "identityPlaceOf";
    private const string KeyAtRoutine = "identityKeyAt";

    private const ulong Domain = 0x4F_57_4E_45_58_54_4E_54UL;

    private const int LeastNamePlaces = 8;

    private const int NamePlaceSpan = 4;

    private const int LeastTypeBits = 5;

    private const int OriginSpan = 31;

    private const int LeastKeyOrigin = 1;

    private const int KeyOriginSpan = 256;

    private const int LeastReserved = 1;

    private const int ReservedSpan = 3;

    private const int KeysPerPiece = 8;

    private const int Walked = 8;

    private const int GatesCost = 2;

    // The first place of the key run contains no key. An array stores zero where an object stores its tag and that zero
    // must read as no type.
    private const int UnkeyedPlaces = 1;

    private static readonly MeaningType Word = Identities.Word;

    public Requirement Requirement => Requirement.Identity;

    public string Form => Name;

    public IReadOnlyCollection<string> Capabilities { get; } = [Identities.DistinguishesReferences];
    /// <inheritdoc />
    public bool EmitsPerSlot => false;

    public IReadOnlyCollection<ENodeOp> PricedOperations { get; } = [ENodeOp.CastCheck];

    public IReadOnlyList<FormNeed> Requires { get; } =
    [
        new FormNeed(Requirement.ExtentAndLifetime, Identities.ExtentGrant),
        new FormNeed(Requirement.Store, Identities.AddressableLocations)
    ];

    public FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, Domain);
        var lift = Identities.PastEveryLocation(chosenSoFar);
        var places = LeastNamePlaces + (int)(words.Next() % NamePlaceSpan);
        var told = 1L << places;
        var types = Identities.TypeKeys(chosenSoFar.Set, LeastTypeBits);

        // This draw is discarded to keep the value of every later parameter.
        words.Next();
        var free = Identities.ExtentOf(chosenSoFar).FreeOf(
            Requirement.Identity,
            LifetimeClass.Dynamic,
            chosenSoFar,
            chosenSoFar.Of(Requirement.ExtentAndLifetime).Parameters);

        var run = types + UnkeyedPlaces;
        var keys = Extents.OriginInside(free, run, LeastKeyOrigin, KeyOriginSpan, words);
        if (keys + run > free.From + free.Locations)
            throw new FormCompositionException(
                $"The Identity form '{Name}' has the keys of {types} types from position {keys} of the dynamic class "
                + $"but the granting form leaves {free.Locations} positions of it free from {free.From}.");

        var reserved = LeastReserved + (long)(words.Next() % ReservedSpan);

        var parameters = FormParameters.None
            .WithChoice(Identities.HostReferenceDecided, ExtentChoice)
            .WithChoice(Identities.OneTypeDecided, ExtentKey)
            .WithNumber(Identities.ExtentLift, lift)
            .WithNumber(NamePlaces, places)
            .WithNumber(Identities.ReferenceCount, told)
            .WithNumber(NameFold, (long)(words.Next() & (ulong)Identities.Masked(places)))
            .WithNumber(NameRotation, (long)(words.Next() % (ulong)places))
            .WithNumber(Identities.TypeCount, types)
            .WithNumber(TypePlaceStep, (long)(words.Next() | 1UL))
            .WithNumber(TypePlaceOrigin, 1 + (long)(words.Next() % OriginSpan))
            .WithNumber(Identities.TypeKeySpread, (long)(words.Next() | 1UL))
            .WithNumber(Identities.TypeKeyFirst, (long)(words.Next() | 1UL))
            .WithNumber(Identities.TypeKeySecond, (long)(words.Next() | 1UL))
            .WithNumber(Identities.ReservedPlaces, reserved)
            .WithNumber(Identities.TagOffset, (long)(words.Next() % (ulong)reserved))
            .WithNumber(Identities.SlotOrigin, 1 + (long)(words.Next() % (Walked - 1)))
            .WithNumber(Identities.SlotReversed, (long)(words.Next() & 1UL))
            .WithNumber(KeyRun, keys);

        parameters = ClaimedRun.Claiming(parameters, LifetimeClass.Dynamic, keys, run);

        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters);
    }

    public long ClaimsFor(LifetimeClass lifetime, RequirementSet set)
    {
        return lifetime is LifetimeClass.Dynamic ? Identities.TypeKeys(set, LeastTypeBits) + UnkeyedPlaces : 0;
    }

    /// <summary>Prices a type question as the call, the result, the read of the extent and the comparison.</summary>
    public IReadOnlyDictionary<ENodeOp, int> CostOf(FormParameters parameters)
    {
        return new Dictionary<ENodeOp, int> { [ENodeOp.CastCheck] = Cost(parameters) };
    }

    /// <summary>Returns one less than the run because its positions are counted from zero.</summary>
    public int CountHostObjects(FormParameters parameters)
    {
        return (int)parameters.Number(Identities.ReferenceCount) - 1;
    }

    public int CountTypes(FormParameters parameters)
    {
        return (int)parameters.Number(Identities.TypeCount);
    }

    public long Holding(long reference, FormParameters parameters)
    {
        if (reference == Identities.Nothing) return Identities.Nothing;

        AssertHostObject(reference, parameters);

        return parameters.Number(Identities.ExtentLift) + PlaceOf(reference, parameters);
    }

    public long HostObjectOf(long word, FormParameters parameters)
    {
        if (word == Identities.Nothing) return Identities.Nothing;

        var places = parameters.Number(NamePlaces);
        var place = (word - parameters.Number(Identities.ExtentLift)) & Identities.Masked(places);

        return unchecked((long)Identities.RotateRight(
                   unchecked((ulong)place), parameters.Number(NameRotation), places))
               ^ parameters.Number(NameFold);
    }

    public bool IsHostObject(long word, FormParameters parameters)
    {
        return unchecked((ulong)word) >= unchecked((ulong)parameters.Number(Identities.ExtentLift));
    }

    public long KeyOf(int type, FormParameters parameters)
    {
        AssertType(type, parameters);
        var mixed = unchecked((ulong)type * (ulong)parameters.Number(Identities.TypeKeySpread))
                    + (ulong)parameters.Number(Identities.TypeKeyFirst);

        mixed ^= mixed >> 31;
        mixed = unchecked(mixed * (ulong)parameters.Number(Identities.TypeKeySecond));
        mixed ^= mixed >> 27;

        return unchecked((long)(mixed | 1UL));
    }

    /// <summary>Returns the position of a type's key in this form's extent. An instance stores that position.</summary>
    public long TagFor(int type, FormParameters parameters)
    {
        AssertType(type, parameters);

        return UnkeyedPlaces
               + (unchecked(type * parameters.Number(TypePlaceStep) + parameters.Number(TypePlaceOrigin))
                  & (parameters.Number(Identities.TypeCount) - 1));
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

    private static long PlaceOf(long reference, FormParameters parameters)
    {
        var places = parameters.Number(NamePlaces);

        return unchecked((long)Identities.RotateLeft(
            unchecked((ulong)((reference ^ parameters.Number(NameFold)) & Identities.Masked(places))),
            parameters.Number(NameRotation),
            places));
    }

    private static void AssertHostObject(long reference, FormParameters parameters)
    {
        if (reference >= 1 && reference < parameters.Number(Identities.ReferenceCount)) return;

        throw new EmissionException(
            $"The Identity form '{Name}' has {parameters.Number(Identities.ReferenceCount)} host objects in its extent "
            + $"but {reference} is not one of them.");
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
               + Identities.ReadsCost
               + Identities.ComparesCost
               + GatesCost
               + (parameters.Number(Identities.TagOffset) == 0 ? 0 : Identities.SpendCount);
    }
}
