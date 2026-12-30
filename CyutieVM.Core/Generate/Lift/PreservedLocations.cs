using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.ExceptionHandling;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Select;
using CyutieVM.Core.Select.Registers;

namespace CyutieVM.Core.Generate.Lift;

/// <summary>Lists which location a region keeps current for the receiver around it.</summary>
internal sealed class PreservedLocations
{
    private static readonly IReadOnlyDictionary<SsaValue, SsaValue?> Nothing = new Dictionary<SsaValue, SsaValue?>();

    private readonly IReadOnlyDictionary<Block, IReadOnlyDictionary<SsaValue, SsaValue?>> _entered;

    private PreservedLocations(IReadOnlyDictionary<Block, IReadOnlyDictionary<SsaValue, SsaValue?>> entered)
    {
        _entered = entered;
    }

    public static PreservedLocations Of(
        LoweredMethod lowered, GlobalRegisterAllocation allocation, IReadOnlySet<SsaVariable> homed)
    {
        Dictionary<Block, Dictionary<SsaValue, SsaValue?>> entered = new(ReferenceEqualityComparer.Instance);
        foreach (var region in lowered.Cfg.ExceptionHandlers)
        {
            var guarded = new HashSet<Block>(region.ProtectedBlocks, ReferenceEqualityComparer.Instance);
            HashSet<SsaValue> reads = [];
            foreach (var handler in region.Handlers)
            {
                Unmerged(lowered, allocation, handler, guarded, homed);
                foreach (var read in Read(allocation, handler))
                    if (guarded.Contains(read.DefBlock) && !homed.Contains(read.Variable))
                        reads.Add(read);
            }

            if (reads.Count == 0)
                continue;

            var entry = GuardedEntry.Of(lowered.Cfg, region.ProtectedBlocks);
            // Read in version order to keep builds reproducible.
            var kept = entered.TryGetValue(entry, out var held) ? held : entered[entry] = [];
            foreach (var read in reads.OrderBy(value => value.Id))
                kept[read] = Reaching(lowered.Ssa, lowered.Cfg.Dominators, allocation, guarded, entry, read);
        }

        Dictionary<Block, IReadOnlyDictionary<SsaValue, SsaValue?>> frozen = new(ReferenceEqualityComparer.Instance);
        foreach (var (block, locations) in entered)
            frozen[block] = locations;

        return new PreservedLocations(frozen);
    }

    /// <summary>
    ///     Returns the slots kept in one home. These are the ones passed in and those a receiver reads a merge of.
    /// </summary>
    public static IReadOnlySet<SsaVariable> Homes(
        LoweredMethod lowered, GlobalRegisterAllocation allocation, IReadOnlySet<SsaVariable> homed)
    {
        HashSet<SsaVariable> homes = [.. homed];
        foreach (var region in lowered.Cfg.ExceptionHandlers)
        {
            var guarded = new HashSet<Block>(region.ProtectedBlocks, ReferenceEqualityComparer.Instance);
            foreach (var handler in region.Handlers)
            foreach (var phi in Merges(lowered.Ssa, handler, guarded))
                if (!homes.Contains(phi.Variable) && Obstacle(lowered, allocation, phi.Variable) is null)
                    homes.Add(phi.Variable);
        }

        return homes;
    }

    /// <summary>
    ///     Returns the locals in one home that may be read before the method assigns them. Their homes must be cleared.
    /// </summary>
    public static IReadOnlySet<SsaVariable> StartingEmpty(LoweredMethod lowered, IReadOnlySet<SsaVariable> homed)
    {
        var ssa = lowered.Ssa;
        List<Block> guarded =
            [.. lowered.Cfg.ExceptionHandlers.Select(region => GuardedEntry.Of(lowered.Cfg, region.ProtectedBlocks))];

        // No edge reaches a receiver. A read in one counts for every region that starts before an assignment.
        return ssa.Definitions
            .Where(value => value.IsEntry && !value.Variable.IsParameter && homed.Contains(value.Variable))
            .Where(value => ssa.IsRead(value)
                            || guarded.Any(entry => ssa.Entering(entry, value.Variable, lowered.Cfg.Dominators)
                                is null or { IsEntry: true }))
            .Select(value => value.Variable)
            .ToHashSet();
    }

    public IReadOnlyDictionary<SsaValue, SsaValue?> Entering(Block block)
    {
        return _entered.TryGetValue(block, out var kept) ? kept : Nothing;
    }

    private static void Unmerged(
        LoweredMethod lowered,
        GlobalRegisterAllocation allocation,
        EhHandler handler,
        IReadOnlySet<Block> guarded,
        IReadOnlySet<SsaVariable> homed)
    {
        foreach (var phi in Merges(lowered.Ssa, handler, guarded))
            if (!homed.Contains(phi.Variable))
                throw new MeaningLiftRefusal(
                    "A receiver reads a merge of a slot's versions that a fault reaches it on. A fault's edge can "
                    + $"carry no copy and no single home stores the slot {phi.Variable.Name}: "
                    + (Obstacle(lowered, allocation, phi.Variable) ?? "it is live but was not homed")
                    + ".");
    }

    private static IEnumerable<SsaPhi> Merges(SsaContext ssa, EhHandler handler, IReadOnlySet<Block> guarded)
    {
        IEnumerable<Block> entered = handler.FilterBlocks is { Count: > 0 } filter
            ? [handler.HandlerEntry, filter[0]]
            : [handler.HandlerEntry];

        foreach (var entry in entered)
        foreach (var phi in ssa.PhisAt(entry))
            if (!ssa.IsDead(phi.Result) && ssa.IsRead(phi.Result) && Guarded(phi, guarded))
                yield return phi;
    }

    private static bool Guarded(SsaPhi phi, IReadOnlySet<Block> guarded)
    {
        if (phi.Sources.Count == 0) return true;

        foreach (var source in phi.Sources)
            if (guarded.Contains(source.Incoming.DefBlock))
                return true;

        return false;
    }

    private static string? Obstacle(LoweredMethod lowered, GlobalRegisterAllocation allocation, SsaVariable variable)
    {
        List<SsaValue> versions = [.. lowered.Ssa.Definitions.Where(value => value.Variable == variable && !lowered.Ssa.IsDead(value))];
        for (var one = 0; one < versions.Count; one++)
        for (var other = one + 1; other < versions.Count; other++)
            if (allocation.Clash(versions[one], versions[other]))
                return $"versions {versions[one]} and {versions[other]} are live at once";

        foreach (var version in versions)
        {
            if (version.IsPhi || version.IsEntry) continue;
            if (!lowered.BlockCodes.TryGetValue(version.DefBlock, out var code) || !code.Outputs.ContainsKey(version))
                return $"version {version} is not passed on by its block";
        }

        return null;
    }

    private static HashSet<SsaValue> Read(GlobalRegisterAllocation allocation, EhHandler handler)
    {
        var read = new HashSet<SsaValue>(allocation.LiveIn(handler.HandlerEntry));
        if (handler.FilterBlocks is { Count: > 0 } filter)
            read.UnionWith(allocation.LiveIn(filter[0]));

        return read;
    }

    private static SsaValue? Reaching(
        SsaContext ssa,
        BlockDominators dominators,
        GlobalRegisterAllocation allocation,
        IReadOnlySet<Block> guarded,
        Block entry,
        SsaValue read)
    {
        foreach (var definition in ssa.Definitions)
            if (definition.Variable == read.Variable
                && definition != read
                && guarded.Contains(definition.DefBlock))
                throw new MeaningLiftRefusal(
                    "A protected region writes a slot a second time and its receiver reads that slot. The lift keeps "
                    + "one home for the slot and stores the reaching value in it once.");

        var reaching = ssa.Entering(entry, read.Variable, dominators);
        if (reaching is null or { IsEntry: true, Variable.IsParameter: false })
            return null;

        // A parameter's arriving value lasts the whole activation and reaches every region.
        return reaching.IsEntry || allocation.LiveIn(entry).Contains(reaching)
            ? reaching
            : throw new MeaningLiftRefusal(
                $"The region of a receiver writes slot {read.Variable} that the receiver reads. The write {reaching} "
                + "reaches the region but nothing passes it in.");
    }
}
