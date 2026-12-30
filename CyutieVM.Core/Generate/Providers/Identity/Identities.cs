using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Boundary;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Identity;

/// <summary>Names what every Identity form publishes and the floor that Identity forms share with Boundary.</summary>
internal static class Identities
{
    public const string DistinguishesReferences = "distinguishes-references";

    public const string ExtentGrant = "grants-an-extent";

    public const string AddressableLocations = "addressable-locations";

    /// <summary>How a host object is distinguished from a location of the engine.</summary>
    public const string HostReferenceDecided = "host-reference-decided";

    public const string OneTypeDecided = "one-type-decided";

    /// <summary>The number of bits above every location of the chosen Store form.</summary>
    public const string FloorBits = "floor-places";

    public const string ReferenceCount = "references-told";

    public const string TypeCount = "types-told";

    /// <summary>
    /// The position past which the extent of a form begins. Every location of the store is below it.
    /// </summary>
    public const string ExtentLift = "extent-lift";

    /// <summary>The multiplier that spreads a type's number into its key.</summary>
    public const string TypeKeySpread = "type-key-spread";

    /// <summary>The first value a key is mixed with.</summary>
    public const string TypeKeyFirst = "type-key-first";

    /// <summary>The second value a key is mixed with.</summary>
    public const string TypeKeySecond = "type-key-second";

    /// <summary>The place in the run of an instance where the value read by a type question is kept.</summary>
    public const string TagOffset = "kept-place";

    /// <summary>The number of locations an instance keeps before its run of dispatch targets.</summary>
    public const string ReservedPlaces = "reserved-places";

    /// <summary>The offset by which a dispatch target is rotated inside its own run.</summary>
    public const string SlotOrigin = "slot-origin";

    /// <summary>Whether that run is walked in reverse.</summary>
    public const string SlotReversed = "slot-reversed";

    public const string ValueOfRoutine = "identityHolds";

    public const string SavedRoutine = "identityHeld";

    public const string HostReferenceRoutine = "identityTells";

    public const string SameRoutine = "identitySame";

    /// <summary>The value both sides read as no object. No host object is stored as it.</summary>
    public const long Nothing = 0;

    public const int Places = 64;

    /// <summary>
    /// The minimum number of bits in which a form stores a host object.
    /// </summary>
    public const int LeastPlaces = 12;

    /// <summary>
    /// The maximum number of bits in which a form stores a host object.
    /// </summary>
    public const int MostPlaces = 40;

    /// <summary>The cost of checking one distinction including placing the result where a caller reads it.</summary>
    public const int DistinctionCost = 2;

    /// <summary>The cost of comparing two values: the difference and the comparison.</summary>
    public const int ComparesCost = 2;

    /// <summary>The cost of reading the value an instance keeps in a run: the position and the read.</summary>
    public const int ReadsCost = 2;

    /// <summary>The cost of reaching past the first place of the run of an instance.</summary>
    public const int SpendCount = 1;

    public static MeaningType Word => WordMasks.Word;

    /// <summary>Gets the names of the family in the order a form above reads them.</summary>
    public static IReadOnlyList<string> Family { get; } =
        [ValueOfRoutine, SavedRoutine, HostReferenceRoutine, SameRoutine];

    public static long PastEveryLocation(FormDescription description)
    {
        return Boundaries.PastEveryLocation(description);
    }

    /// <summary>
    /// Returns the smallest number of bits that a value above every location of the chosen Store form occupies.
    /// </summary>
    public static int FloorPlaces(long past)
    {
        var places = LeastPlaces;
        while (places < Places && Masked(places) < past) places++;

        return places;
    }

    /// <summary>
    /// Returns how many type keys a form has. It is a power of two of at least the given width that covers every named
    /// type.
    /// </summary>
    public static long TypeKeys(RequirementSet set, int places)
    {
        var held = 1L << places;
        while (held < set.TypesNamed) held <<= 1;

        return held;
    }

    public static long Masked(long places)
    {
        if (places >= 1 && places < Places) return (1L << (int)places) - 1;

        throw new ArgumentOutOfRangeException(
            nameof(places), places, "A run of bits is at least one bit and shorter than the whole value.");
    }

    /// <summary>Writes a value rotated within its low bits by a chosen amount.</summary>
    public static MeaningValue WriteRotateLeft(IEngineTarget target, MeaningValue value, long by, long places)
    {
        AssertRotation(by, places);
        if (by == 0) return value;

        var up = WordMasks.Both(
            target,
            target.Compute(MeaningEffect.ShiftLeft, Word, [value, target.Constant(Word, by)]),
            target.Constant(Word, Masked(places)));

        var down = target.Compute(
            MeaningEffect.ShiftRight, Word, [value, target.Constant(Word, places - by)]);

        return WordMasks.Either(target, up, down);
    }

    /// <summary>Returns a value rotated within its low bits.</summary>
    public static ulong RotateLeft(ulong value, long by, long places)
    {
        AssertRotation(by, places);
        if (by == 0) return value;

        return ((value << (int)by) | (value >> (int)(places - by))) & (ulong)Masked(places);
    }

    /// <summary>Returns a value rotated right within its low bits.</summary>
    public static ulong RotateRight(ulong value, long by, long places)
    {
        return by == 0 ? value : RotateLeft(value, places - by, places);
    }

    /// <summary>Returns where one dispatch target is among all of them when walked from a chosen origin.</summary>
    public static long WalkedTo(int slot, int slots, long origin, bool reversed)
    {
        if (slots < 1)
            throw new ArgumentOutOfRangeException(nameof(slots), slots, "A run of dispatch targets has at least one.");
        if (slot < 0 || slot >= slots)
            throw new ArgumentOutOfRangeException(
                nameof(slot), slot, $"A run of {slots} dispatch targets has none at this position.");

        var walked = reversed ? slots - 1 - slot : slot;

        return (walked + origin) % slots;
    }

    /// <summary>Throws if no provider implements the Extent form a description chose.</summary>
    public static IExtentAndLifetimeForm ExtentOf(FormDescription description)
    {
        var chosen = description.Of(Requirement.ExtentAndLifetime);

        return FormCatalog.ProviderOf(chosen) as IExtentAndLifetimeForm
               ?? throw new FormCompositionException(
                   $"The Extent and lifetime form '{chosen.Form}' grants no extent. An Identity form has no place for "
                   + "an instance or a host object.");
    }

    public static IReadOnlyList<ApiMethod> Locations(EngineBuild build)
    {
        return build.ApiOf(Requirement.Store).EntriesFor(AddressableLocations);
    }

    public static IReadOnlyList<ApiMethod> Declared(IEngineTarget target)
    {
        return
        [
            target.DeclareRoutine(ValueOfRoutine, Word, [Word]),
            target.DeclareRoutine(SavedRoutine, Word, [Word]),
            target.DeclareRoutine(HostReferenceRoutine, Word, [Word]),
            target.DeclareRoutine(SameRoutine, Word, [Word, Word])
        ];
    }

    public static MeaningValue Reading(ApiMethod reads, MeaningValue position, IEngineTarget target)
    {
        return StoreSite.Read(
            target, reads, target.Constant(Word, StoredClasses.Ordinal(LifetimeClass.Dynamic)), position);
    }

    public static void Writing(
        ApiMethod writes, MeaningValue position, MeaningValue word, IEngineTarget target)
    {
        StoreSite.Write(
            target, writes, target.Constant(Word, StoredClasses.Ordinal(LifetimeClass.Dynamic)), position, word);
    }

    public static MeaningValue WriteDistinction(
        IReadOnlyList<ApiMethod> distinguishes,
        MeaningOp question,
        IEngineTarget target,
        string form)
    {
        if (question.Effect is not MeaningEffect.Distinguish)
            throw new EmissionException(
                $"The Identity form '{form}' received a distinction from an operation of {question.Effect}.");

        if (distinguishes.Count != Family.Count)
            throw new EmissionException(
                $"The Identity form '{form}' decides its distinctions through {Family.Count} routines and the "
                + $"engine API exposes {distinguishes.Count}.");

        return question.Operands.Count switch
        {
            1 => target.Call(distinguishes[IdentityRoutines.IsHostReference], [question.Operands[0]])
                 ?? throw new EmissionException(
                     $"The Identity form '{form}' distinguishes host objects from other values and returned nothing."),
            2 => target.Call(distinguishes[IdentityRoutines.HasSameType], [question.Operands[0], question.Operands[1]])
                 ?? throw new EmissionException(
                     $"The Identity form '{form}' distinguishes one type from another and returned nothing."),
            _ => throw new EmissionException(
                $"The Identity form '{form}' received a distinction over {question.Operands.Count} values. One value "
                + "tests ownership and two test a type.")
        };
    }

    private static void AssertRotation(long by, long places)
    {
        if (places >= 2 && places < Places && by >= 0 && by < places) return;

        throw new ArgumentOutOfRangeException(
            nameof(by), by,
            $"A rotation of {by} bits within a run of {places} bits is outside it. A run has at least two bits and "
            + "fewer than a whole value.");
    }
}
