using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Program;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit;

internal sealed class PlacementRoutines
{
    private const string FindName = "placementFinds";

    private const string StoreName = "placementHolds";

    private const int MostRoutines = 3;

    private const int SitesApiece = 64;

    private const int MostBuildRoutines = 40;

    private const int LeastBuildRoutines = 16;

    private const int SitesPerBuildRoutine = 4;

    private const ulong FindingDomain = 0x50_4C_41_43_45_46_49_4E;
    private const ulong StoreDomain = 0x50_4C_41_43_45_48_4F_4C;

    private readonly IReadOnlyList<ApiMethod> _buildFinds;
    private readonly IReadOnlyList<ApiMethod> _buildStores;
    private readonly RoutineSet? _buildFindSet;
    private readonly RoutineSet? _buildStoreSet;
    private readonly IReadOnlyList<IReadOnlyList<ApiMethod>> _finds;
    private readonly IReadOnlyList<IReadOnlyList<ApiMethod>> _holds;
    private readonly IReadOnlyList<RoutineSet> _findSets;
    private readonly IReadOnlyList<RoutineSet> _holdSets;

    private PlacementRoutines(
        IReadOnlyList<ApiMethod> placedFinds,
        IReadOnlyList<ApiMethod> placedHolds,
        RoutineSet? placedFindDeck,
        RoutineSet? placedHoldDeck,
        IReadOnlyList<IReadOnlyList<ApiMethod>> finds,
        IReadOnlyList<IReadOnlyList<ApiMethod>> holds,
        IReadOnlyList<RoutineSet> findDecks,
        IReadOnlyList<RoutineSet> holdDecks)
    {
        _buildFinds = placedFinds;
        _buildStores = placedHolds;
        _buildFindSet = placedFindDeck;
        _buildStoreSet = placedHoldDeck;
        _finds = finds;
        _holds = holds;
        _findSets = findDecks;
        _holdSets = holdDecks;
    }

    public static PlacementRoutines Declare(
        IEngineTarget target,
        PlacementAccess access,
        RecordClasses classes,
        ulong seed,
        bool placed,
        int slots,
        int sites,
        Func<int, IReadOnlyList<ApiMethod>>? family)
    {
        var finding = new WordStream(seed, FindingDomain);
        var holding = new WordStream(seed, StoreDomain);
        List<ApiMethod> placedFinds = [];
        List<ApiMethod> placedHolds = [];
        if (placed)
        {
            var count = Math.Clamp(
                LeastBuildRoutines + (int)(finding.Next() % (MostBuildRoutines - LeastBuildRoutines + 1)),
                1,
                Math.Max(1, sites / SitesPerBuildRoutine));

            for (var at = 0; at < count; at++)
            {
                var finder = target.DeclareRoutine(FindName + at, WordMasks.Word, [WordMasks.Word, WordMasks.Word]);
                var (readClass, readPosition) = target.Begin(finder);
                WriteFinding(
                    target,
                    finder,
                    StoredWords.Site(target, readClass, readPosition),
                    access,
                    classes,
                    readClass,
                    readPosition,
                    finding);
                placedFinds.Add(finder);

                var holder = target.DeclareRoutine(StoreName + at, null, [WordMasks.Word, WordMasks.Word, WordMasks.Word]);
                var (writeClass, writePosition, word) = target.Begin(holder);
                WriteStore(
                    target,
                    holder,
                    StoredWords.Site(target, writeClass, writePosition),
                    access,
                    writeClass,
                    writePosition,
                    word,
                    holding);
                placedHolds.Add(holder);
            }
        }

        List<IReadOnlyList<ApiMethod>> slotFinds = [];
        List<IReadOnlyList<ApiMethod>> slotHolds = [];
        List<RoutineSet> findDecks = [];
        List<RoutineSet> holdDecks = [];
        for (var slot = 0; family is not null && slot < slots; slot++)
        {
            var routines = family(slot);
            var count = Math.Clamp(
                1 + (int)(finding.Next() % MostRoutines), 1, Math.Max(1, sites / slots / SitesApiece));

            List<ApiMethod> finders = [];
            List<ApiMethod> holders = [];
            for (var at = 0; at < count; at++)
            {
                var finder = target.DeclareRoutine(
                    FindName + slot + "_" + at, WordMasks.Word, [WordMasks.Word, WordMasks.Word]);

                WriteRecoveredFinding(target, finder, access, classes, routines, finding);
                finders.Add(finder);

                var holder = target.DeclareRoutine(
                    StoreName + slot + "_" + at, null, [WordMasks.Word, WordMasks.Word]);

                WriteRecoveredStore(target, holder, access, routines, holding);
                holders.Add(holder);
            }

            slotFinds.Add(finders);
            slotHolds.Add(holders);
            findDecks.Add(new RoutineSet(finding, count));
            holdDecks.Add(new RoutineSet(holding, count));
        }

        return new PlacementRoutines(
            placedFinds,
            placedHolds,
            placed ? new RoutineSet(finding, placedFinds.Count) : null,
            placed ? new RoutineSet(holding, placedHolds.Count) : null,
            slotFinds,
            slotHolds,
            findDecks,
            holdDecks);
    }

    public ApiMethod FindRoutine()
    {
        return _buildFinds[(_buildFindSet ?? throw MissingRoutines()).Next()];
    }

    public ApiMethod StoreRoutine()
    {
        return _buildStores[(_buildStoreSet ?? throw MissingRoutines()).Next()];
    }

    /// <summary>Returns a routine of one slot that finds an operand from its position and ordinal.</summary>
    public ApiMethod FindRoutine(int slot)
    {
        return _finds[slot][_findSets[slot].Next()];
    }

    /// <summary>
    /// Returns a routine of one slot that stores a value in the location the result of a position names.
    /// </summary>
    public ApiMethod StoreRoutine(int slot)
    {
        return _holds[slot][_holdSets[slot].Next()];
    }

    private static void WriteRecoveredFinding(
        IEngineTarget target,
        ApiMethod finds,
        PlacementAccess access,
        RecordClasses classes,
        IReadOnlyList<ApiMethod> family,
        WordStream words)
    {
        var (record, operand) = target.Begin(finds);
        var shape = target.Call(family[RecoveredOperations.ShapeAt], [record, operand])
                    ?? throw new EmissionException(
                        "A record declares the classes its values live in and this one given none.");

        var named = target.Call(family[RecoveredOperations.ShapeClassAt], [shape, operand])
                    ?? throw new EmissionException(
                        "A shape names the class one operand lives in and this one named none.");

        var at = target.Call(family[RecoveredOperations.OperandAt], [record, operand])
                 ?? throw new EmissionException(
                     "A record declares the value finding one operand and this one given none.");

        WriteFinding(target, finds, StoredWords.Site(target, record, operand), access, classes, named, at, words);
    }

    private static void WriteFinding(
        IEngineTarget target,
        ApiMethod self,
        MeaningValue site,
        PlacementAccess access,
        RecordClasses classes,
        MeaningValue named,
        MeaningValue at,
        WordStream words)
    {
        long[] tested =
        [
            classes.Immediate, classes.Addressable, StoredClasses.Ordinal(LifetimeClass.Activation)
        ];

        var arms = new EngineLabel[tested.Length];
        for (var index = 0; index < arms.Length; index++) arms[index] = target.Label();

        foreach (var index in ShuffleOrder(words, tested.Length))
            target.GoToWhen(IsClass(target, named, tested[index]), true, arms[index]);

        target.Return(
            StoreSite.Rekey(
                target,
                access.Transfers,
                target.Call(access.Reads, [named, at])
                ?? throw new EmissionException(
                    "A read returns the value a location contains and this one returned nothing."),
                access.Reads,
                self,
                StoredWords.Site(target, named, at),
                site));

        foreach (var index in ShuffleOrder(words, tested.Length))
        {
            target.Mark(arms[index]);
            if (index == 0)
            {
                target.Return(StoreSite.Carry(target, access.Transfers, at, self, site));

                continue;
            }

            if (index == 1)
            {
                var address = target.Call(access.Points, [at])
                              ?? throw new EmissionException(
                                  "An address is a value and the routine that returns one returned nothing.");

                target.Return(StoreSite.Carry(target, access.Transfers, address, self, site));

                continue;
            }

            target.Return(
                StoreSite.Rekey(
                    target,
                    access.Transfers,
                    target.Call(access.ReadMethod, [at, site])
                    ?? throw new EmissionException(
                        "A value an activation contains is a value and the routine reading one returned nothing."),
                    access.ReadMethod,
                    self,
                    StoredWords.Site(target, at, site),
                    site));
        }

        target.End();
    }

    private static void WriteRecoveredStore(
        IEngineTarget target,
        ApiMethod holds,
        PlacementAccess access,
        IReadOnlyList<ApiMethod> family,
        WordStream words)
    {
        var (record, word) = target.Begin(holds);
        var combined = target.Call(family[RecoveredOperations.ResultAt], [record])
                       ?? throw new EmissionException(
                           "A record declares the value finding its result and this one given none.");

        var named = target.Compute(
            MeaningEffect.ShiftRight,
            WordMasks.Word,
            [combined, target.Constant(WordMasks.Word, ProgramNeeds.ResultPositionBits)]);

        var position = WordMasks.Both(
            target,
            combined,
            target.Constant(WordMasks.Word, (1L << ProgramNeeds.ResultPositionBits) - 1));

        WriteStore(target, holds, StoredWords.Site(target, record), access, named, position, word, words);
    }

    private static void WriteStore(
        IEngineTarget target,
        ApiMethod self,
        MeaningValue site,
        PlacementAccess access,
        MeaningValue named,
        MeaningValue position,
        MeaningValue word,
        WordStream words)
    {
        var running = target.Label();
        var nowhere = target.Label();
        var runningFirst = (words.Next() & 1) == 0;
        var isRunning = IsClass(target, named, StoredClasses.Ordinal(LifetimeClass.Activation));
        var held = WordMasks.AtMost(
            target,
            named,
            target.Constant(WordMasks.Word, StoredClasses.Ordinal(LifetimeClass.Constant)));

        if (runningFirst)
        {
            target.GoToWhen(isRunning, true, running);
            target.GoToWhen(held, false, nowhere);
        }
        else
        {
            target.GoToWhen(held, false, nowhere);
            target.GoToWhen(isRunning, true, running);
        }

        target.Call(
            access.Writes,
            [
                named,
                position,
                StoreSite.Rekey(
                    target, access.Transfers, word, self, access.Writes, site, StoredWords.Site(target, named, position))
            ]);
        target.Return(null);
        target.Mark(running);
        target.Call(
            access.Stores,
            [
                position,
                StoreSite.Rekey(
                    target, access.Transfers, word, self, access.Stores, site, StoredWords.Site(target, position, site)),
                site
            ]);
        target.Return(null);
        target.Mark(nowhere);
        target.Return(null);
        target.End();
    }

    private static EmissionException MissingRoutines()
    {
        return new EmissionException(
            "No routine of the build finds or stores a value a placement names because no handler runs a record.");
    }

    private static MeaningValue IsClass(IEngineTarget target, MeaningValue where, long named)
    {
        return target.Compare(MeaningRelation.Equal, where, target.Constant(WordMasks.Word, named));
    }

    private static int[] ShuffleOrder(WordStream words, int count)
    {
        var order = new int[count];
        for (var at = 0; at < count; at++) order[at] = at;

        for (var at = 0; at < count - 1; at++)
        {
            var picked = at + (int)(words.Next() % (ulong)(count - at));
            (order[at], order[picked]) = (order[picked], order[at]);
        }

        return order;
    }

    private sealed class RoutineSet
    {
        private readonly WordStream _words;
        private readonly int[] _order;
        private int _at;

        public RoutineSet(WordStream words, int count)
        {
            _words = words;
            _order = ShuffleOrder(words, count);
            _at = 0;
        }

        public int Next()
        {
            if (_at == _order.Length)
            {
                var again = ShuffleOrder(_words, _order.Length);
                Array.Copy(again, _order, again.Length);
                _at = 0;
            }

            return _order[_at++];
        }
    }
}
