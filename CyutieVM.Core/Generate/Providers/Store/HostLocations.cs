using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;

namespace CyutieVM.Core.Generate.Providers.Store;

/// <summary>The routines that relate a value over a Store form's router for a location chosen at run time.</summary>
internal sealed class HostLocations
{
    private const string ReadsRoutine = "hostReads";
    private const string WritesRoutine = "hostWrites";
    private const string ConstantsRoutine = "hostReadsAConstant";
    private const string StoredReadsRoutine = "hostReadsStored";
    private const string StoredWritesRoutine = "hostWritesStored";

    private HostLocations(
        ApiMethod reads, ApiMethod writes, ApiMethod constants, ApiMethod storedReads, ApiMethod storedWrites)
    {
        Reads = reads;
        Writes = writes;
        Constants = constants;
        StoredReads = storedReads;
        StoredWrites = storedWrites;
    }

    /// <summary>Gets the routine that reads a location by class and position and returns what it means.</summary>
    public ApiMethod Reads { get; }

    public ApiMethod Writes { get; }

    public ApiMethod Constants { get; }

    /// <summary>Gets the routine that reads a location by class and position and returns the stored value.</summary>
    public ApiMethod StoredReads { get; }

    public ApiMethod StoredWrites { get; }

    public static HostLocations Declare(IEngineTarget target)
    {
        return new HostLocations(
            target.DeclareRoutine(ReadsRoutine, WordMasks.Word, [WordMasks.Word, WordMasks.Word]),
            target.DeclareRoutine(WritesRoutine, null, [WordMasks.Word, WordMasks.Word, WordMasks.Word]),
            target.DeclareRoutine(ConstantsRoutine, WordMasks.Word, [WordMasks.Word]),
            target.DeclareRoutine(StoredReadsRoutine, WordMasks.Word, [WordMasks.Word, WordMasks.Word]),
            target.DeclareRoutine(StoredWritesRoutine, null, [WordMasks.Word, WordMasks.Word, WordMasks.Word]));
    }

    public void Write(
        IEngineTarget target,
        ApiMethod reads,
        ApiMethod writes,
        ApiMethod constants,
        PortDivision reading,
        PortDivision writing,
        SiteRelation relation)
    {
        WriteReads(target, Reads, reads, reading, relation, false);
        WriteWrites(target, Writes, writes, writing, relation, false);
        WriteReads(target, StoredReads, reads, reading, relation, true);
        WriteWrites(target, StoredWrites, writes, writing, relation, true);
        WriteConstantRead(target, constants, relation.Of(reading.StorageOfClass(LifetimeClass.Constant)));
    }

    private static void WriteReads(
        IEngineTarget target,
        ApiMethod routine,
        ApiMethod reads,
        PortDivision division,
        SiteRelation relation,
        bool carried)
    {
        var received = target.Begin(routine);
        var (lifetime, position) = received;
        var word = target.Call(reads, received)
                   ?? throw new EmissionException($"A read returns the value of a location and {reads} returned none.");

        var key = carried
            ? StoredWords.Key(target, relation, routine.Name, StoredWords.Site(target, lifetime, position))
            : null;
        var tails = JumpToTails(target, received, division);
        foreach (var (storage, tail) in tails)
        {
            target.Mark(tail);
            target.Return(relation.Of(storage).UnmaskedValue(target, lifetime, position, word, key));
        }

        target.End();
    }

    private static void WriteWrites(
        IEngineTarget target,
        ApiMethod routine,
        ApiMethod writes,
        PortDivision division,
        SiteRelation relation,
        bool carried)
    {
        var received = target.Begin(routine);
        var (lifetime, position, word) = received;
        var key = carried
            ? StoredWords.Key(target, relation, routine.Name, StoredWords.Site(target, lifetime, position))
            : null;
        var tails = JumpToTails(target, received, division);
        foreach (var (storage, tail) in tails)
        {
            target.Mark(tail);
            var stored = relation.Of(storage).Masking(target, lifetime, position, word, key);
            target.Call(writes, [lifetime, position, stored]);
            target.Return(null);
        }

        target.End();
    }

    private void WriteConstantRead(IEngineTarget target, ApiMethod reads, SiteRelation relation)
    {
        var received = target.Begin(Constants);
        var position = received[0];
        var word = target.Call(reads, received)
                   ?? throw new EmissionException($"A read returns the value of a location and {reads} returned none.");

        target.Return(relation.UnmaskedValueAs(target, LifetimeClass.Constant, position, word));
        target.End();
    }

    private static SortedDictionary<int, EngineLabel> JumpToTails(
        IEngineTarget target, IReadOnlyList<MeaningValue> received, PortDivision division)
    {
        SortedDictionary<int, EngineLabel> tails = new();
        for (var port = 0; port < division.Count; port++)
            if (!tails.ContainsKey(division.StorageOfPort(port)))
                tails[division.StorageOfPort(port)] = target.Label();

        var classes = division.CellClasses;
        foreach (var lifetime in classes)
            if (!tails.ContainsKey(division.StorageOfClass(lifetime)))
                tails[division.StorageOfClass(lifetime)] = target.Label();

        if (classes.Count == 0)
            throw new EmissionException("A constant is a cell but no port of this Store form has one.");

        var cells = target.Label();
        var temporary = WordMasks.Same(
            target, received[0], target.Constant(WordMasks.Word, StoredClasses.Ordinal(LifetimeClass.Temporary)));

        var inside = WordMasks.AtMost(target, received[1], target.Constant(WordMasks.Word, division.Named - 1));
        target.GoToWhen(WordMasks.Both(target, temporary, inside), false, cells);
        for (var port = 0; port < division.Count; port++)
        {
            var storage = division.StorageOfPort(port);
            if (port + 1 == division.Count)
            {
                target.GoTo(tails[storage]);

                continue;
            }

            if (division.StorageOfPort(port + 1) == storage) continue;

            var below = WordMasks.AtMost(
                target, received[1], target.Constant(WordMasks.Word, division.To(port) - 1));

            target.GoToWhen(below, true, tails[storage]);
        }

        target.Mark(cells);
        foreach (var lifetime in classes)
        {
            var same = WordMasks.Same(
                target, received[0], target.Constant(WordMasks.Word, StoredClasses.Ordinal(lifetime)));

            target.GoToWhen(same, true, tails[division.StorageOfClass(lifetime)]);
        }

        target.GoTo(tails[division.StorageOfClass(classes[^1])]);

        return tails;
    }
}
