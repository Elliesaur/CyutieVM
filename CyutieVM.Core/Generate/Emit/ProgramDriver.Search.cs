using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Faults;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit;

// The search that runs before anything is cleared. A caller's receivers are reached only after the callee frees its
// record. This search frees nothing and reads where each nested program stopped and which record it ran in.
internal sealed partial class ProgramDriver
{
    private const string ProgramStoppedAt = "programStoppedAt";

    private const string ProgramStoppedIn = "programStoppedIn";
    private const string ProgramBouncedChain = "programBouncedChain";
    private const string ProgramBouncedRecord = "programBouncedRecord";
    private const string ProgramFilterWalked = "programFilterWalk";
    private const string FaultSearchTable = "faultSearchTable";
    private const string FaultSearchFound = "faultSearchFound";
    private const string FaultSearchFloor = "faultSearchFloor";
    private const string FaultSearchAt = "faultSearchAt";
    private const string FaultSearchDepth = "faultSearchDepth";
    private const string FaultSearchTop = "faultSearchTop";
    private const string FaultSearchVerdict = "faultSearchVerdict";
    private const string ProgramFilterEntered = "programFilterEntered";
    private const string ProgramFilterOwner = "programFilterOwner";
    private const string ProgramFilterTop = "programFilterTop";
    private const string ProgramFilterActive = "programFilterActive";
    private const string FaultSearched = "faultSearch";
    private const string FaultSearchBottom = "faultSearchBottom";
    private const string FaultSearchSite = "faultSearchSite";
    private const string FaultSearchSiteRecord = "faultSearchSiteRecord";
    private const string FaultFinished = "faultDischarged";
    private const string FaultFloorsBelow = "faultFloors";
    private const string ProgramContinued = "programContinue";
    private const string ProgramStoredOn = "programStoredOn";
    private const string ProgramStoredBelow = "programStoredBelow";
    private const string ProgramMarkedWalk = "programMarkedWalk";
    private const string ProgramEntryWalk = "programEntryWalk";

    private const int SearchFields = 5;

    private const int SearchAccepts = 0;

    private const int SearchEnclosing = 1;

    private const int SearchKind = 2;

    private const int SearchFilterAt = 3;

    private const int SearchFilterProgram = 4;

    private const long SearchClause = 0;

    private const long SearchFinally = 1;

    private const long SearchFilter = 2;

    private const long SearchNone = -1;

    private ApiState? _stopChain;
    private ApiState? _stopRecord;
    private ApiState? _bouncedChain;
    private ApiState? _bouncedRecord;
    private ApiState? _searchTable;
    private ApiState? _found;
    private ApiState? _searchFloor;
    private ApiState? _searchAt;
    private ApiState? _searchDepth;
    private ApiState? _searchBottom;
    private ApiState? _siteDepth;
    private ApiState? _siteRecord;
    private ApiState? _searchTop;
    private ApiState? _verdict;
    private ApiState? _filterEntered;
    private ApiState? _filterOwner;
    private ApiState? _filterTop;
    private ApiState? _filterActive;
    private ApiState? _finished;
    private ApiState? _resumeHere;
    private ApiState? _carriedBelow;
    private ApiState? _floorsBelow;
    private ApiMethod? _search;
    private ApiMethod? _filterWalks;
    private ApiMethod? _continueWalk;
    private ApiMethod? _markedWalk;
    private ApiMethod? _entryWalk;

    private bool _inFilter;

    private ApiState Deepest()
    {
        return _deepest ?? throw new EmissionException("No location was declared for how deep a walk has been.");
    }

    private void Searching()
    {
        if (!_build.Description.Set.Needs(Requirement.Faults) || _receivers.Count == 0) return;

        var target = _build.Target;
        _stopChain = target.DeclareExtent(ProgramStoppedAt, WordMasks.Word, _nestedLive);
        target.BoundRun(_stopChain, Deepest());
        _bouncedChain = target.DeclareState(ProgramBouncedChain, WordMasks.Word);
        _searchTable = target.DeclareExtent(FaultSearchTable, WordMasks.Word, _receivers.Count * SearchFields);
        _found = target.DeclareState(FaultSearchFound, WordMasks.Word);
        _searchFloor = target.DeclareState(FaultSearchFloor, WordMasks.Word);
        _searchAt = target.DeclareState(FaultSearchAt, WordMasks.Word);
        _searchDepth = target.DeclareState(FaultSearchDepth, WordMasks.Word);
        _searchBottom = target.DeclareState(FaultSearchBottom, WordMasks.Word);
        _search = target.DeclareRoutine(
            FaultSearched, null, [WordMasks.Word, WordMasks.Word, WordMasks.Word, WordMasks.Word]);
        if (target.HasClauses)
        {
            _finished = target.DeclareState(FaultFinished, WordMasks.Word);
            _resumeHere = target.DeclareState(ProgramStoredOn, WordMasks.Word);
            _floorsBelow = target.DeclareExtent(FaultFloorsBelow, WordMasks.Word, _nestedLive);
            target.BoundRun(_floorsBelow, Deepest());
            _continueWalk = target.DeclareRoutine(ProgramContinued, null, [WordMasks.Word]);
            _entryWalk = target.DeclareRoutine(ProgramEntryWalk, null, [WordMasks.Word]);
            if (_carriedOn is not null)
            {
                _carriedBelow = target.DeclareExtent(ProgramStoredBelow, WordMasks.Word, _nestedLive);
                target.BoundRun(_carriedBelow, Deepest());
                _markedWalk = target.DeclareRoutine(ProgramMarkedWalk, null, [WordMasks.Word]);
            }
        }

        if (!_receivers.Any(receiver => receiver.Filter is not null)) return;

        _stopRecord = target.DeclareExtent(ProgramStoppedIn, WordMasks.Word, _nestedLive);
        target.BoundRun(_stopRecord, Deepest());
        _bouncedRecord = target.DeclareState(ProgramBouncedRecord, WordMasks.Word);
        _searchTop = target.DeclareState(FaultSearchTop, WordMasks.Word);
        _siteDepth = target.DeclareState(FaultSearchSite, WordMasks.Word);
        _siteRecord = target.DeclareState(FaultSearchSiteRecord, WordMasks.Word);
        _verdict = target.DeclareState(FaultSearchVerdict, WordMasks.Word);
        _filterEntered = target.DeclareState(ProgramFilterEntered, WordMasks.Word);
        _filterOwner = target.DeclareState(ProgramFilterOwner, WordMasks.Word);
        _filterTop = target.DeclareState(ProgramFilterTop, WordMasks.Word);
        _filterActive = target.DeclareState(ProgramFilterActive, WordMasks.Word);
        _filterWalks = target.DeclareRoutine(ProgramFilterWalked, null, [WordMasks.Word]);
    }

    private void WriteSearchTable()
    {
        if (_searchTable is not { } table) return;

        var chosen = _build.Description.Of(Requirement.Faults);
        var form = Serving<IFaultsForm>(Requirement.Faults);
        List<long> words = [];
        foreach (var receiver in _receivers)
        {
            words.Add(receiver.PendingRun is null ? form.Accepting(receiver.Receiver, chosen.Parameters) : 0);
            words.Add(receiver.Enclosing?.Named ?? SearchNone);
            words.Add(
                receiver.PendingRun is not null ? SearchFinally
                : receiver.Filter is not null ? SearchFilter
                : SearchClause);

            words.Add(receiver.Filter ?? 0);
            words.Add(receiver.Program);
        }

        _build.Target.WriteRun(table, 0, words);
    }

    private void WriteSearchRoutine()
    {
        if (_search is not { } search
            || _stopChain is not { } stops
            || _searchTable is not { } table
            || _found is not { } found
            || _searchFloor is not { } floor
            || _searchAt is not { } at
            || _searchDepth is not { } depth
            || _searchBottom is not { } bottom
            || _nested is not { } nested)
            return;

        var target = _build.Target;
        var chosen = _build.Description.Of(Requirement.Faults);
        var form = Serving<IFaultsForm>(Requirement.Faults);
        var reachable = Family(Requirement.Faults, FaultReachable, null);
        var word = WordMasks.Word;
        var (firstRow, startDepth, lowest, callRecord) = target.Begin(search);
        var carrier = form.WriteInFlight(reachable, target, chosen.Parameters);
        var one = target.Constant(word, 1);
        var none = target.Constant(word, SearchNone);

        target.Write(found, none);
        target.Write(at, firstRow);
        var topDepth = target.Compute(MeaningEffect.Subtract, word, [target.Read(nested), one]);
        target.Write(depth, topDepth);
        target.Write(bottom, target.Read(floor));
        if (_searchTop is { } searchTop) target.Write(searchTop, topDepth);
        if (_siteDepth is { } siteDepth) target.Write(siteDepth, none);

        // A host call's filter starts at the activation that made the host call. That one is below the top while
        // activations the callee entered are live. Every other site starts at the top.
        var fromTop = target.Label();
        target.GoToWhen(target.Compare(MeaningRelation.Equal, startDepth, none), true, fromTop);
        target.Write(depth, startDepth);
        target.Write(bottom, lowest);
        if (_siteDepth is { } siteStart && _siteRecord is { } siteRecord)
        {
            target.Write(siteStart, startDepth);
            target.Write(siteRecord, callRecord);
        }

        target.Mark(fromTop);

        var top = target.Label();
        var next = target.Label();
        var lower = target.Label();
        var taken = target.Label();
        var filtering = _filterWalks is null ? null : target.Label();
        target.Mark(top);

        var row = target.Read(at);
        var valid = WordMasks.AtMost(target, row, target.Constant(word, _receivers.Count - 1));
        target.GoToWhen(valid, false, lower);

        var start = target.Compute(MeaningEffect.Multiply, word, [row, target.Constant(word, SearchFields)]);
        var kind = target.Read(table, Sum(start, SearchKind));
        target.GoToWhen(
            target.Compare(MeaningRelation.Equal, kind, target.Constant(word, SearchFinally)), true, next);

        if (filtering is not null)
            target.GoToWhen(
                target.Compare(MeaningRelation.Equal, kind, target.Constant(word, SearchFilter)), true, filtering);

        var accepts = target.Read(table, Sum(start, SearchAccepts));
        var took = target.Call(reachable[FaultRoutines.Accepts], [carrier, accepts])
                   ?? throw new EmissionException("The routine that decides a willingness returned none.");

        target.GoToWhen(took, true, taken);
        target.GoTo(next);

        if (filtering is not null && _filterWalks is { } walks && _verdict is { } verdict && _searchTop is { } limit)
        {
            target.Mark(filtering);
            RunFilter(walks, verdict, limit, start, carrier);
            target.GoToWhen(
                target.Compare(MeaningRelation.NotEqual, target.Read(verdict), target.Constant(word, 0)),
                true,
                taken);
        }

        target.Mark(next);
        target.Write(at, target.Read(table, Sum(start, SearchEnclosing)));
        target.GoTo(top);

        target.Mark(taken);
        target.Write(found, row);
        target.Return(null);

        target.Mark(lower);
        var finished = target.Label();
        var here = target.Read(depth);
        target.GoToWhen(target.Compare(MeaningRelation.Less, target.Read(bottom), here), false, finished);

        var beneath = target.Compute(MeaningEffect.Subtract, word, [here, one]);
        target.Write(depth, beneath);
        target.Write(at, target.Read(stops, beneath));
        target.GoTo(top);

        target.Mark(finished);
        target.Write(found, none);
        target.Return(null);
        target.End();
    }

    private void RunFilter(
        ApiMethod walks,
        ApiState verdict,
        ApiState searchTop,
        MeaningValue start,
        MeaningValue carrier)
    {
        var target = _build.Target;
        var word = WordMasks.Word;
        var chosen = _build.Description.Of(Requirement.Faults);
        var form = Serving<IFaultsForm>(Requirement.Faults);
        var reachable = Family(Requirement.Faults, FaultReachable, null);
        var records = Family(Requirement.Activation, ActivationRecords, null);
        var table = _searchTable ?? throw new EmissionException("The search has no table.");
        var depth = _searchDepth ?? throw new EmissionException("The search has no depth.");
        var at = _searchAt ?? throw new EmissionException("The search has no row.");
        var returned = Bouncing().Returned;

        var heldWord = form.WriteLiveInFlight(reachable, target, chosen.Parameters);
        var walking = target.States.FirstOrDefault(
                          state => string.Equals(state.Name, ReachableFaults.WalkingLocation, StringComparison.Ordinal))
                      ?? throw new EmissionException(
                          "The Faults form declares no location for whether a fault is walking and none can be set "
                          + "aside.");

        var atBefore = target.Read(at);
        var depthBefore = target.Read(depth);
        var topBefore = target.Read(searchTop);
        var cursorBefore = ReadCursor();
        var returnedBefore = target.Read(returned);
        var bottomLocation = _searchBottom ?? throw new EmissionException("The search has no bottom.");
        var siteLocation = _siteDepth ?? throw new EmissionException("The search has no start.");
        var siteRecordLocation = _siteRecord ?? throw new EmissionException("The search has no start record.");
        var bottomBefore = target.Read(bottomLocation);
        var siteBefore = target.Read(siteLocation);
        var siteRecordBefore = target.Read(siteRecordLocation);

        var owner = _filterOwner ?? throw new EmissionException("The search has no owner.");
        var topmost = _filterTop ?? throw new EmissionException("The search has no top.");
        var ownerBefore = target.Read(owner);
        var topmostBefore = target.Read(topmost);
        target.Write(topmost, cursorBefore);
        target.Write(owner, cursorBefore);

        var inTop = target.Label();
        target.GoToWhen(target.Compare(MeaningRelation.Equal, depthBefore, topBefore), true, inTop);
        var viaStops = target.Label();
        target.GoToWhen(target.Compare(MeaningRelation.Equal, depthBefore, siteBefore), false, viaStops);
        var atSite = siteRecordBefore;
        target.Write(owner, atSite);
        WriteCursor(atSite);
        target.GoTo(inTop);

        target.Mark(viaStops);
        var stoppedIn = target.Read(_stopRecord ?? throw new EmissionException("The search has no records."), depthBefore);
        target.Write(owner, stoppedIn);
        WriteCursor(stoppedIn);
        target.Mark(inTop);

        target.Call(records[ActivationRoutines.Begin], [target.Read(table, Sum(start, SearchFilterAt))]);
        target.Write(returned, target.Constant(word, 0));
        var active = _filterActive ?? throw new EmissionException("The search has no filter flag.");
        var activeBefore = target.Read(active);
        target.Write(active, target.Constant(word, 1));
        target.Write(_filterEntered ?? throw new EmissionException("The search has no entry flag."), target.Constant(word, 1));
        target.Write(verdict, target.Constant(word, 0));
        target.Write(walking, target.Constant(word, 0));
        target.Call(walks, [target.Read(table, Sum(start, SearchFilterProgram))]);

        target.Write(active, activeBefore);
        WriteCursor(cursorBefore);
        target.Write(owner, ownerBefore);
        target.Write(topmost, topmostBefore);
        target.Write(returned, returnedBefore);
        target.Write(at, atBefore);
        target.Write(depth, depthBefore);
        target.Write(searchTop, topBefore);
        target.Write(bottomLocation, bottomBefore);
        target.Write(siteLocation, siteBefore);
        target.Write(siteRecordLocation, siteRecordBefore);
        form.WriteCrossed(reachable, FaultObjectOf(heldWord), carrier, target, chosen.Parameters);
    }

    private void Searches(IReadOnlyList<CatchReceiver> chain)
    {
        if (_search is not { } search || _inFilter) return;

        var word = WordMasks.Word;
        _build.Target.Call(
            search,
            [
                _build.Target.Constant(word, chain.Count > 0 ? chain[0].Named : SearchNone),
                _build.Target.Constant(word, SearchNone),
                _build.Target.Constant(word, 0),
                _build.Target.Constant(word, 0)
            ]);
        if (_filterWalks is not null) PutControlUnlessExecuting(_at);
    }

    private void DefersCleanup(IReadOnlyList<CatchReceiver> chain, bool raised)
    {
        if (_continueWalk is null || _found is not { } found || _inFilter) return;

        var target = _build.Target;
        var chosen = _build.Description.Of(Requirement.Faults);
        var form = Serving<IFaultsForm>(Requirement.Faults);
        var reachable = Family(Requirement.Faults, FaultReachable, null);
        var zero = target.Constant(WordMasks.Word, 0);
        var skip = target.Label();

        if (!raised) target.GoToWhen(form.WriteUnwinding(reachable, target, chosen.Parameters), false, skip);

        if (_filterActive is { } active)
            target.GoToWhen(
                target.Compare(MeaningRelation.NotEqual, target.Read(active), zero), true, skip);

        target.GoToWhen(
            target.Compare(MeaningRelation.NotEqual, target.Read(found), target.Constant(WordMasks.Word, SearchNone)),
            true,
            skip);

        target.TryClause();
        form.WriteLeave(reachable, target, chosen.Parameters);
        target.OpenClause();
        CleanupBody(chain);
        target.CloseClause();
        target.Mark(skip);
    }

    private void CallWalk(ApiMethod walks, MeaningValue starts)
    {
        var target = _build.Target;
        if (_continueWalk is null || _finished is not { } finished)
        {
            target.Call(walks, [starts]);

            return;
        }

        SaveStack(true);
        target.Protect();
        target.Call(walks, [starts]);
        target.OpenFilter();
        target.CloseFilter(
            target.Compare(MeaningRelation.NotEqual, target.Read(finished), target.Constant(WordMasks.Word, 0)));

        target.Write(finished, target.Constant(WordMasks.Word, 0));
        RestoreStack();
        target.Accepted();
    }

    private void EntryWalk()
    {
        if (_entryWalk is not { } entry) return;

        var walks = _walks ?? throw new EmissionException("No routine was declared for the walk.");
        var start = _build.Target.Begin(entry)[0];
        CallWalk(walks, start);
        _build.Target.Return(null);
        _build.Target.End();
    }

    private void EnterWalk(ApiMethod walks, MeaningValue starts)
    {
        var target = _build.Target;
        if (!target.HasClauses || _nested is not { } count)
        {
            CallWalk(walks, starts);

            return;
        }

        var framing = Framing();
        var depth = target.Read(count);
        var top = framing?.WriteTop(target);
        target.TryClause();
        if (_entryWalk is { } entry) target.Call(entry, [starts]);
        else target.Call(walks, [starts]);

        target.OpenClause();
        target.Write(count, depth);
        if (framing is not null && top is not null) framing.WriteRestore(target, top);

        target.CloseClause();
        target.Write(count, depth);
        if (framing is not null && top is not null) framing.WriteRestore(target, top);
    }

    private void MarkedWalk()
    {
        if (_markedWalk is not { } marked) return;

        var walks = _walks ?? throw new EmissionException("No routine was declared for the walk.");
        var start = _build.Target.Begin(marked)[0];
        CallWalk(walks, start);
        _build.Target.Return(null);
        _build.Target.End();
    }

    private void CleanupBody(IReadOnlyList<CatchReceiver> chain)
    {
        if (_continueWalk is not { } continues
            || _finished is not { } finished
            || _resumeHere is not { } resume
            || _searchFloor is not { } searching)
            throw new EmissionException("This build has no walk a clause can carry on.");

        var target = _build.Target;
        var chosen = _build.Description.Of(Requirement.Faults);
        var form = Serving<IFaultsForm>(Requirement.Faults);
        var reachable = Family(Requirement.Faults, FaultReachable, null);
        var zero = target.Constant(WordMasks.Word, 0);
        var one = target.Constant(WordMasks.Word, 1);
        var floor = target.Read(searching);

        var pending = chain.FirstOrDefault(receiver => receiver.PendingRun is not null);
        if (pending is { PendingRun: { } owes })
        {
            form.WriteClear(reachable, owes, target, chosen.Parameters);
            target.Write(resume, one);
            target.Call(continues, [zero]);
        }
        else
        {
            form.WriteCarriesOn(reachable, null, target, chosen.Parameters);
            target.Call(continues, [one]);
        }

        if (_carriedBelow is { } below && _carriedOn is { } carried)
        {
            var kept = target.Label();
            target.GoToWhen(form.WriteUnwinding(reachable, target, chosen.Parameters), false, kept);
            target.Write(carried, target.Read(below, floor));
            target.Mark(kept);
        }

        form.WriteLeave(reachable, target, chosen.Parameters);
        target.Write(finished, one);
        EngineRefusal.Raise(target, EngineRefusal.FaultEscaped);
    }

    private HostCallStart? GetHostCallStart(MeaningOp operation)
    {
        if (_continueWalk is null
            || _found is null
            || _searchFloor is not { } floor
            || _nested is not { } count
            || _inFilter
            || operation.Filtering
            || _executing is not null)
            return null;

        var target = _build.Target;
        target.TryClause();
        var depth = target.Compute(
            MeaningEffect.Subtract, WordMasks.Word, [target.Read(count), target.Constant(WordMasks.Word, 1)]);

        return new HostCallStart(depth, target.Read(floor), ReadCursor());
    }

    private void CallSearch(IReadOnlyList<CatchReceiver> chain, HostCallStart start)
    {
        var search = _search ?? throw new EmissionException("This build has no search.");
        var target = _build.Target;
        target.Call(
            search,
            [target.Constant(WordMasks.Word, HeadOf(chain)), start.Depth, start.Floor, start.Record]);
    }

    private ApiState WalkingFlag()
    {
        return _build.Target.States.FirstOrDefault(
                   state => string.Equals(state.Name, ReachableFaults.WalkingLocation, StringComparison.Ordinal))
               ?? throw new EmissionException("The Faults form declares no location for whether a fault is walking.");
    }

    private MeaningValue BranchCondition()
    {
        var target = _build.Target;
        var found = _found ?? throw new EmissionException("This build has no search.");

        return target.Compare(
            MeaningRelation.NotEqual, target.Read(found), target.Constant(WordMasks.Word, SearchNone));
    }

    private MeaningValue? Found(CatchReceiver receiver)
    {
        if (_found is not { } found) return null;

        var target = _build.Target;

        return target.Compare(
            MeaningRelation.Equal, target.Read(found), target.Constant(WordMasks.Word, receiver.Named));
    }

    private void WriteVerdict(MeaningOp operation)
    {
        var target = _build.Target;
        var verdict = _verdict ?? throw new EmissionException("This build has no filter to return.");
        target.Write(
            verdict,
            operation.Operands.Count > 0 ? WordOf(operation, 0) : target.Constant(WordMasks.Word, 0));
    }

    private void FilterCalls()
    {
        if (_filterTop is { } top) WriteCursor(_build.Target.Read(top));
    }

    private void WriteFilterReturn()
    {
        if (_filterOwner is { } owner) WriteCursor(_build.Target.Read(owner));
    }

    private void ClearVerdict()
    {
        var verdict = _verdict ?? throw new EmissionException("This build has no filter to return.");
        _build.Target.Write(verdict, NextNumber(0));
    }

    private MeaningValue ReadCursor()
    {
        var target = _build.Target;
        var running = Serving<IActivationForm>(Requirement.Activation)
            .RunningRecordOf(_build.Description.Of(Requirement.Activation).Parameters);

        if (running.RecordAt is { } heldAt)
            return StoreSite.Read(
                target,
                Family(Requirement.Store, AddressableLocations, null)[StoreRoutines.Read],
                NextNumber(StoredClasses.Ordinal(running.Lifetime)),
                NextNumber(heldAt));

        return target.Read(CursorLocation(running));
    }

    private void WriteCursor(MeaningValue word)
    {
        var target = _build.Target;
        var running = Serving<IActivationForm>(Requirement.Activation)
            .RunningRecordOf(_build.Description.Of(Requirement.Activation).Parameters);

        if (running.RecordAt is { } heldAt)
        {
            StoreSite.Write(
                target,
                Family(Requirement.Store, AddressableLocations, null)[StoreRoutines.Write],
                NextNumber(StoredClasses.Ordinal(running.Lifetime)),
                NextNumber(heldAt),
                word);

            return;
        }

        target.Write(CursorLocation(running), word);
    }

    private ApiState CursorLocation(RunningRecord running)
    {
        return _build.Target.States.FirstOrDefault(
                   state => string.Equals(state.Name, running.RecordIn, StringComparison.Ordinal))
               ?? throw new EmissionException(
                   $"The Activation form keeps its running record in '{running.RecordIn}' but this target contains "
                   + "nothing by that name.");
    }

    private static long HeadOf(IReadOnlyList<CatchReceiver> chain)
    {
        return chain.Count > 0 ? chain[0].Named : SearchNone;
    }

    private MeaningValue Sum(MeaningValue start, int field)
    {
        var target = _build.Target;

        return target.Compute(MeaningEffect.Add, WordMasks.Word, [start, target.Constant(WordMasks.Word, field)]);
    }

    private sealed class HostCallStart
    {
        public HostCallStart(MeaningValue depth, MeaningValue floor, MeaningValue record)
        {
            Depth = depth;
            Floor = floor;
            Record = record;
        }

        public MeaningValue Depth { get; }

        public MeaningValue Floor { get; }

        public MeaningValue Record { get; }
    }
}
