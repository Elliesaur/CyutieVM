using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Suspension;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit;

// The members a framework reaches a stopped activation through. They live here because resuming runs a program and a
// Suspension form reaches neither Program nor Control.
internal sealed partial class ProgramDriver
{
    private const int ContinueRoutine = 0;

    private const int TakeMachineRoutine = 1;

    private const int ReturnRoutine = 2;

    private const int ReportsStatus = 3;

    private const int Subscribes = 4;

    private const int ReturnNothingRoutine = 5;

    // The low 32 bits of the state (-2) that the compiler gives a finished state machine.
    private const long FinishedState = 0xFFFF_FFFEL;

    private const long LowHalf = 0xFFFF_FFFFL;

    private void Shape()
    {
        if (!_build.Description.Set.Needs(Requirement.Suspension)) return;

        var chosen = _build.Description.Of(Requirement.Suspension);
        var form = Serving<ISuspensionForm>(Requirement.Suspension);
        var resumable = Family(Requirement.Suspension, Resumable, null);
        var faces = Suspensions.GetInterfaceMembers(_build.Target);

        StoredOn(form, resumable, chosen, faces[ContinueRoutine]);
        WriteTakeMachine(faces[TakeMachineRoutine]);
        ReturnThrough(form, resumable, chosen, faces[ReturnRoutine], true);
        ReportedThrough(resumable, chosen, faces[ReportsStatus]);
        SubscribedThrough(resumable, chosen, faces[Subscribes]);
        ReturnThrough(form, resumable, chosen, faces[ReturnNothingRoutine], false);
    }

    private void StoredOn(
        ISuspensionForm form,
        IReadOnlyList<ApiMethod> resumable,
        FormChoice chosen,
        ApiMethod carriesOn)
    {
        var target = _build.Target;
        var storedOn = _carriedOn
                        ?? throw new EmissionException(
                            "This build has no Suspension form and there is no store for activations.");

        var named = target.Begin(carriesOn)[0];
        var outer = target.Read(storedOn);
        target.Write(storedOn, named);
        var program = form.WriteRecover(
            resumable,
            Family(Requirement.Store, AddressableLocations, null),
            named, Suspensions.ProgramWord, WordMasks.Word, target, chosen.Parameters);

        form.WriteResume(resumable, named, target, chosen.Parameters);
        Restored(form, resumable, chosen, named, program);
        if (_carriedBelow is { } below && _nested is { } count) target.Write(below, outer, target.Read(count));

        target.Call(
            _markedWalk
            ?? _walks
            ?? throw new EmissionException(
                "No routine was declared for the walk and a resumption runs no program."),
            [program]);

        Suspensions.WriteKeep(
            resumable,
            Family(Requirement.Store, AddressableLocations, null),
            named,
            chosen.Parameters.Number(Suspensions.StatusAt),
            target.Constant(WordMasks.Word, Suspensions.Succeeded),
            target);

        Suspensions.WriteKeep(
            resumable,
            Family(Requirement.Store, AddressableLocations, null),
            named,
            chosen.Parameters.Number(Suspensions.ResultAt),
            ReturnValue(),
            target);

        var again = target.Read(storedOn);
        target.Write(storedOn, outer);
        var heldAgain = target.Label();
        target.GoToWhen(WordMasks.AnyBitSet(target, again), false, heldAgain);
        Finished(form, resumable, chosen, named, program, heldAgain);
        form.WriteGiveUp(resumable, named, target, chosen.Parameters);
        target.Mark(heldAgain);

        target.Return(null);
        target.End();
    }

    // A machine's record outlives each walk. A walk that did not stop frees it only if the machine finished and its
    // cell still refers to the record. The cell is cleared first to prevent a double free.
    private void Finished(
        ISuspensionForm form,
        IReadOnlyList<ApiMethod> resumable,
        FormChoice chosen,
        MeaningValue named,
        MeaningValue program,
        EngineLabel kept)
    {
        var target = _build.Target;
        var free = target.Label();
        var finished = target.Constant(WordMasks.Word, FinishedState);
        var low = target.Constant(WordMasks.Word, LowHalf);
        var resumed = _programs.Values
            .Where(one => one is { Suspends: true, Machine: not null })
            .OrderBy(one => one.Id);
        foreach (var runs in resumed)
        {
            var cells = runs.Machine!;
            var other = target.Label();
            target.GoToWhen(
                target.Compare(
                    MeaningRelation.Equal, program, target.Constant(WordMasks.Word, NameOf(runs.Id))),
                false,
                other);

            var machine = form.WriteRecover(
                resumable,
                Family(Requirement.Store, AddressableLocations, null),
                named,
                Suspensions.FirstInputWord,
                WordMasks.Word,
                target,
                chosen.Parameters);

            var state = WordMasks.Both(
                target, ReadCell(WordMasks.Sum(target, machine, target.Constant(WordMasks.Word, cells.State))), low);
            target.GoToWhen(target.Compare(MeaningRelation.Equal, state, finished), false, kept);

            var cell = WordMasks.Sum(target, machine, target.Constant(WordMasks.Word, cells.Record));
            target.GoToWhen(target.Compare(MeaningRelation.Equal, ReadCell(cell), named), false, kept);
            WriteCell(cell, target.Constant(WordMasks.Word, 0));
            target.GoTo(free);

            target.Mark(other);
        }

        target.Mark(free);
    }

    private void Restored(
        ISuspensionForm form,
        IReadOnlyList<ApiMethod> resumable,
        FormChoice chosen,
        MeaningValue named,
        MeaningValue program)
    {
        var target = _build.Target;
        foreach (var (stopped, inputs, values) in _stopping)
        {
            if (values == 0) continue;

            var past = target.Label();
            target.GoToWhen(
                target.Compare(
                    MeaningRelation.Equal, program, target.Constant(WordMasks.Word, NameOf(stopped))),
                false,
                past);

            for (var at = 0; at < values; at++)
                StoreAt(
                    at,
                    form.WriteRecover(
                        resumable,
                        Family(Requirement.Store, AddressableLocations, null),
                        named,
                        Suspensions.FirstInputWord + inputs + at,
                        WordMasks.Word,
                        target,
                        chosen.Parameters));

            target.Mark(past);
        }
    }

    private MeaningValue ReturnValue()
    {
        var chosen = _build.Description.Of(Requirement.Activation);
        var returned = Serving<IActivationForm>(Requirement.Activation).WriteResult(
            Family(Requirement.Activation, ActivationRecords, null)[ActivationRoutines.TakeResult],
            Family(Requirement.Store, AddressableLocations, null),
            _build.Target.Constant(WordMasks.Word, Suspensions.NothingReturnsTo),
            _build.Target,
            chosen.Parameters);

        return _build.Target.Call(
                   _returnsAsObject
                   ?? throw new EmissionException(
                       "No entry was declared for a result and nothing contains one as a thing the host has."),
                   [returned])
               ?? throw new EmissionException(
                   "A result is passed as a host object and the entry returned none.");
    }

    private void WriteTakeMachine(ApiMethod takes)
    {
        _build.Target.Begin(takes);
        _build.Target.Return(null);
        _build.Target.End();
    }

    private void ReturnThrough(
        ISuspensionForm form,
        IReadOnlyList<ApiMethod> resumable,
        FormChoice chosen,
        ApiMethod setsResult,
        bool reads)
    {
        var target = _build.Target;
        var named = target.Begin(setsResult)[0];
        var result = reads
            ? Suspensions.WriteRecover(
                resumable,
                Family(Requirement.Store, AddressableLocations, null),
                named,
                chosen.Parameters.Number(Suspensions.ResultAt),
                MeaningType.Reference,
                target,
                chosen.Form)
            : null;

        form.WriteGiveUp(resumable, named, target, chosen.Parameters);
        target.Return(result);
        target.End();
    }

    private void ReportedThrough(
        IReadOnlyList<ApiMethod> resumable, FormChoice chosen, ApiMethod reports)
    {
        var target = _build.Target;
        var named = target.Begin(reports)[0];
        var kept = Suspensions.WriteRecover(
            resumable,
            Family(Requirement.Store, AddressableLocations, null),
            named,
            chosen.Parameters.Number(Suspensions.StatusAt),
            WordMasks.Word,
            target,
            chosen.Form);

        target.Return(target.Compute(MeaningEffect.Convert, ApiShape.Token, [kept]));
        target.End();
    }

    private void SubscribedThrough(
        IReadOnlyList<ApiMethod> resumable, FormChoice chosen, ApiMethod subscribes)
    {
        var target = _build.Target;
        var (suspension, continuation, state, token, flags) = target.Begin(subscribes);
        Suspensions.WriteKeep(
            resumable,
            Family(Requirement.Store, AddressableLocations, null),
            suspension,
            chosen.Parameters.Number(Suspensions.ContinuationAt),
            continuation,
            target);

        Suspensions.WriteKeep(
            resumable,
            Family(Requirement.Store, AddressableLocations, null),
            suspension,
            chosen.Parameters.Number(Suspensions.StateAt),
            state,
            target);

        Suspensions.WriteKeep(
            resumable,
            Family(Requirement.Store, AddressableLocations, null),
            suspension,
            chosen.Parameters.Number(Suspensions.VersionAt),
            target.Compute(MeaningEffect.Convert, WordMasks.Word, [token]),
            target);

        Suspensions.WriteKeep(
            resumable,
            Family(Requirement.Store, AddressableLocations, null),
            suspension,
            chosen.Parameters.Number(Suspensions.FlagsAt),
            target.Compute(MeaningEffect.Convert, WordMasks.Word, [flags]),
            target);

        target.Return(null);
        target.End();
    }
}
