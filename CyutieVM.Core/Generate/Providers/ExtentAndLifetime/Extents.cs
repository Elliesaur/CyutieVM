using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.ExtentAndLifetime;

/// <summary>
/// Provides the choices shared by every Extent and lifetime form for the run of locations of one class.
/// </summary>
internal static class Extents
{
    /// <summary>
    /// The minimum number of locations in a band of records when no compile bounds how deep they nest.
    /// </summary>
    public const long Recursing = 1L << 19;

    /// <summary>The minimum number of activations in a band when no compile bounds how deep they nest.</summary>
    public const long NestedWhereUnbounded = 210_000;

    /// <summary>The most locations an addressable space spans. A run is indexed by an int.</summary>
    public const long AddressLimit = int.MaxValue;

    private const long WordsPerInput = 3;

    private const long SpareEighths = 6;

    private const long Eighths = 8;

    private static readonly Dictionary<LifetimeClass, (long Least, long Span)> Spans = new()
    {
        [LifetimeClass.Temporary] = (64, 192),
        [LifetimeClass.Activation] = (1024, 3073),
        [LifetimeClass.Dynamic] = (4096, 12288),
        [LifetimeClass.Constant] = (256, 768)
    };

    /// <summary>Chooses where a run begins inside a free extent with room above it for what must fit.</summary>
    public static long OriginInside(
        (long From, long Locations) free, long needed, long least, long span, WordStream words)
    {
        var headroom = Math.Max(0, free.Locations - needed);

        return free.From + Math.Min(least + (long)(words.Next() % (ulong)span), headroom);
    }

    /// <summary>Chooses a location count for a class that is at least what this build's programs need.</summary>
    public static long Holding(LifetimeClass lifetime, WordStream words, RequirementSet set)
    {
        var (least, span) = Spans[lifetime];

        return Math.Max(least, Needed(lifetime, set)) + (long)(words.Next() % (ulong)span);
    }

    /// <summary>
    /// Returns the number of positions outside the grant in the dynamic class counted from its first.
    /// </summary>
    public static long PositionsOutside(long bound, RequirementSet set)
    {
        var held = set.Needed.MemoryPositions + Claimed(set);
        var room = Math.Max(0, bound - Needed(LifetimeClass.Dynamic, set));

        return Math.Min(bound, held + (room * SpareEighths / Eighths));
    }

    public static long Needed(LifetimeClass lifetime, RequirementSet set)
    {
        var needs = set.Needed;

        return lifetime switch
        {
            LifetimeClass.Constant => needs.Words + needs.Locations(lifetime) + KeyWords.Reserved(set),
            LifetimeClass.Activation => Banded(needs),
            LifetimeClass.Dynamic => needs.Locations(lifetime) + Claimed(set) + ClaimedNeeds.Granted(set),
            _ => needs.Locations(lifetime)
        };
    }

    private static long Claimed(RequirementSet set)
    {
        var claimed = 0L;
        foreach (var requirement in FormDependencies.Order)
            if (set.Needs(requirement))
                claimed += ClaimedNeeds.Of(requirement, LifetimeClass.Dynamic, set);

        return claimed;
    }

    private static long Banded(ProgramNeeds needs)
    {
        var record = (long)needs.Locations(LifetimeClass.Activation)
                     + (needs.Inputs * WordsPerInput)
                     + ProgramNeeds.RecordReserves;

        return needs.Nested < ProgramFacts.UnboundedActivation
            ? record * (needs.Nested + 1)
            : Math.Max(record * (NestedWhereUnbounded + 1), Recursing);
    }
}
