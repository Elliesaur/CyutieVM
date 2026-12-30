using System.Runtime.CompilerServices;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;

namespace CyutieVM.Core.Generate.Providers.Store;

internal static class StoreSite
{
    private static readonly ConditionalWeakTable<ApiMethod, StackRoutines> Stacks = new();

    public static MeaningValue Read(
        IEngineTarget target, ApiMethod reads, MeaningValue classWord, MeaningValue position)
    {
        MeaningValue[] arguments = [classWord, position];
        if (StorePorts.Behind(reads) is not { } ports) return RequireValue(target.Call(reads, arguments));

        if (!target.RelatesAtSites || ports.StorageNamed(arguments) is not { } storage)
        {
            ports.CountHostedSite();

            return RequireValue(target.Call(ports.Hosted, arguments));
        }

        var stored = RequireValue(StorePorts.Calling(target, reads, arguments));
        ports.CountSite();

        return target.Relating(
            () => ports.RelationOf(storage).UnmaskedValueAs(target, (LifetimeClass)classWord.Bits, position, stored));
    }

    public static void Write(
        IEngineTarget target, ApiMethod writes, MeaningValue classWord, MeaningValue position, MeaningValue word)
    {
        if (StorePorts.Behind(writes) is not { } ports)
        {
            target.Call(writes, [classWord, position, word]);

            return;
        }

        if (!target.RelatesAtSites || ports.StorageNamed([classWord, position]) is not { } storage)
        {
            ports.CountHostedSite();
            target.Call(ports.Hosted, [classWord, position, word]);

            return;
        }

        var stored = target.Relating(
            () => ports.RelationOf(storage).MaskingAs(target, (LifetimeClass)classWord.Bits, position, word));
        ports.CountSite();
        StorePorts.Calling(target, writes, [classWord, position, stored]);
    }

    public static void PublishStack(
        ApiMethod push, ApiMethod peek, SiteRelation relation, ApiMethod reads, ApiMethod writes)
    {
        var stack = new StackRoutines(
            relation,
            StorePorts.Behind(reads) ?? throw new EmissionException($"{reads} routes between no ports."),
            StorePorts.Behind(writes) ?? throw new EmissionException($"{writes} routes between no ports."));

        Stacks.AddOrUpdate(push, stack);
        Stacks.AddOrUpdate(peek, stack);
    }

    public static void Push(
        IEngineTarget target, ApiMethod push, MeaningValue classWord, MeaningValue slot, MeaningValue word)
    {
        if (!Stacks.TryGetValue(push, out var stack))
        {
            target.Call(push, [classWord, slot, word]);

            return;
        }

        var stored = target.Relating(
            () => classWord.Lifetime is LifetimeClass.Constant
                ? stack.Relation.MaskingAs(target, (LifetimeClass)classWord.Bits, slot, word)
                : stack.Relation.Masking(target, classWord, slot, word));
        stack.Writes.CountSite();
        target.Call(push, [classWord, slot, stored]);
    }

    public static MeaningValue Peek(
        IEngineTarget target, ApiMethod peek, MeaningValue classWord, MeaningValue slot, MeaningValue depth)
    {
        var stored = RequireValue(target.Call(peek, [classWord, slot, depth]));
        if (!Stacks.TryGetValue(peek, out var stack)) return stored;

        stack.Reads.CountSite();

        return target.Relating(() => stack.Relation.UnmaskedValueAs(target, LifetimeClass.Temporary, slot, stored));
    }

    /// <summary>Writes the stored form of a value for a host call into or out of a routine at one site.</summary>
    public static MeaningValue Carry(
        IEngineTarget target, ApiMethod writes, MeaningValue word, ApiMethod routine, MeaningValue? site = null)
    {
        return StorePorts.Behind(writes) is { } ports
            ? StoredWords.Carry(target, ports.Relation, word, routine.Name, site)
            : word;
    }

    public static MeaningValue Uncarry(
        IEngineTarget target, ApiMethod writes, MeaningValue carried, ApiMethod routine, MeaningValue? site = null)
    {
        return StorePorts.Behind(writes) is { } ports
            ? StoredWords.Uncarry(target, ports.Relation, carried, routine.Name, site)
            : carried;
    }

    /// <summary>Converts a stored value to another routine and site without forming what it means.</summary>
    public static MeaningValue Rekey(
        IEngineTarget target,
        ApiMethod writes,
        MeaningValue carried,
        ApiMethod from,
        ApiMethod to,
        MeaningValue? fromSite = null,
        MeaningValue? toSite = null)
    {
        return StorePorts.Behind(writes) is { } ports
            ? StoredWords.Rekeyed(target, ports.Relation, carried, from.Name, to.Name, fromSite, toSite)
            : carried;
    }

    /// <summary>Writes a value stored for one routine into a location without unmasking it first.</summary>
    public static void WriteStored(
        IEngineTarget target,
        ApiMethod writes,
        MeaningValue classWord,
        MeaningValue position,
        MeaningValue carried,
        ApiMethod routine,
        MeaningValue? site = null)
    {
        if (StorePorts.Behind(writes) is not { } ports)
        {
            target.Call(writes, [classWord, position, carried]);

            return;
        }

        if (!target.RelatesAtSites)
        {
            ports.CountHostedSite();
            target.Call(ports.Hosted, [classWord, position, carried]);

            return;
        }

        if (ports.StorageNamed([classWord, position]) is not { } storage)
            throw new EmissionException("A value is written only where its storage is known and this one's is not.");

        var stored = target.Relating(
            () => ports.RelationOf(storage).MaskingAs(
                target,
                (LifetimeClass)classWord.Bits,
                position,
                carried,
                StoredWords.Key(target, ports.Relation, routine.Name, site)));

        ports.CountSite();
        StorePorts.Calling(target, writes, [classWord, position, stored]);
    }

    /// <summary>Reads a location and returns the value in the stored form of one routine.</summary>
    public static MeaningValue ReadStored(
        IEngineTarget target,
        ApiMethod reads,
        ApiMethod writes,
        MeaningValue classWord,
        MeaningValue position,
        ApiMethod routine,
        MeaningValue? site = null)
    {
        MeaningValue[] arguments = [classWord, position];
        if (StorePorts.Behind(reads) is not { } ports) return RequireValue(target.Call(reads, arguments));

        if (!target.RelatesAtSites)
        {
            ports.CountHostedSite();

            return RequireValue(target.Call(ports.Hosted, arguments));
        }

        if (ports.StorageNamed(arguments) is not { } storage)
            throw new EmissionException("A value is read only where its storage is known and this one's is not.");

        var stored = RequireValue(StorePorts.Calling(target, reads, arguments));
        ports.CountSite();
        var keying = StorePorts.Behind(writes)?.Relation ?? ports.Relation;

        return target.Relating(
            () => ports.RelationOf(storage).UnmaskedValueAs(
                target,
                (LifetimeClass)classWord.Bits,
                position,
                stored,
                StoredWords.Key(target, keying, routine.Name, site)));
    }

    /// <summary>Relates a value stored for one routine as a location of the given class would.</summary>
    public static MeaningValue Relate(
        IEngineTarget target,
        ApiMethod writes,
        LifetimeClass lifetime,
        MeaningValue position,
        MeaningValue carried,
        ApiMethod routine,
        MeaningValue? site = null)
    {
        if (!target.RelatesAtSites || StorePorts.Behind(writes) is not { } ports) return carried;

        var classWord = target.Constant(WordMasks.Word, StoredClasses.Ordinal(lifetime));
        var storage = ports.StorageNamed([classWord, position])
                      ?? throw new EmissionException($"No storage is named for {lifetime} at a value.");

        return target.Relating(
            () => ports.RelationOf(storage).MaskingAs(
                target,
                (LifetimeClass)classWord.Bits,
                position,
                carried,
                StoredWords.Key(target, ports.Relation, routine.Name, site)));
    }

    /// <summary>Turns a value returned by <see cref="Relate" /> back into the stored form of one routine.</summary>
    public static MeaningValue Unmask(
        IEngineTarget target,
        ApiMethod writes,
        LifetimeClass lifetime,
        MeaningValue position,
        MeaningValue stored,
        ApiMethod routine,
        MeaningValue? site = null)
    {
        if (!target.RelatesAtSites || StorePorts.Behind(writes) is not { } ports) return stored;

        var classWord = target.Constant(WordMasks.Word, StoredClasses.Ordinal(lifetime));
        var storage = ports.StorageNamed([classWord, position])
                      ?? throw new EmissionException($"No storage is named for {lifetime} at a value.");

        return target.Relating(
            () => ports.RelationOf(storage).UnmaskedValueAs(
                target,
                (LifetimeClass)classWord.Bits,
                position,
                stored,
                StoredWords.Key(target, ports.Relation, routine.Name, site)));
    }

    /// <summary>
    /// Returns the routines that store a value over the router for a location chosen at run time. The read comes first.
    /// </summary>
    public static IReadOnlyList<ApiMethod> UseStored(IReadOnlyList<ApiMethod> access, string caller)
    {
        if (access.Count != 2
            || StorePorts.Behind(access[StoreRoutines.Read]) is not { Stored: { } reads } readPorts
            || StorePorts.Behind(access[StoreRoutines.Write]) is not { Stored: { } writes })
            return access;

        readPorts.CountHostedCaller(caller);

        return [reads, writes];
    }

    /// <summary>
    /// Returns the routines that relate over the router for a location chosen at run time. The read comes first.
    /// </summary>
    public static IReadOnlyList<ApiMethod> UseHosted(IReadOnlyList<ApiMethod> access, string caller)
    {
        if (access.Count != 2
            || StorePorts.Behind(access[StoreRoutines.Read]) is not { } reads
            || StorePorts.Behind(access[StoreRoutines.Write]) is not { } writes)
            return access;

        reads.CountHostedCaller(caller);

        return [reads.Hosted, writes.Hosted];
    }

    public static ApiMethod? UseHostedConstants(IReadOnlyList<ApiMethod> access, string caller)
    {
        if (access.Count < 1
            || StorePorts.Behind(access[StoreRoutines.Read]) is not { HostedConstants: { } hosted } ports)
            return null;

        ports.CountHostedCaller(caller);

        return hosted;
    }

    private sealed class StackRoutines
    {
        public StackRoutines(SiteRelation relation, StorePorts reads, StorePorts writes)
        {
            Relation = relation;
            Reads = reads;
            Writes = writes;
        }

        public SiteRelation Relation { get; }

        public StorePorts Reads { get; }

        public StorePorts Writes { get; }
    }

    private static MeaningValue RequireValue(MeaningValue? word)
    {
        return word
               ?? throw new EmissionException(
                   "A read returns the value of a location and this one returned nothing.");
    }
}
