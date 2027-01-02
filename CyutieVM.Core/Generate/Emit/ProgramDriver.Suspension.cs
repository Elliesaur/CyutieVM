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

    private void Shape()
    {
        if (!_build.Description.Set.Needs(Requirement.Suspension)) return;

        var chosen = _build.Description.Of(Requirement.Suspension);
        var form = Serving<ISuspensionForm>(Requirement.Suspension);
        var resumable = Family(Requirement.Suspension, Resumable, null);
        var faces = Suspensions.GetInterfaceMembers(_build.Target);

        WriteFinish(form, resumable, chosen);
        StoredOn(form, resumable, chosen, faces[ContinueRoutine]);
        WriteTakeMachine(faces[TakeMachineRoutine]);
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
            named, Suspensions.ProgramWord, target, chosen.Parameters);

        form.WriteResume(resumable, named, target, chosen.Parameters);
        if (_carriedBelow is { } below && _nested is { } count) target.Write(below, outer, target.Read(count));

        target.Call(
            _markedWalk
            ?? _walks
            ?? throw new EmissionException(
                "No routine was declared for the walk and a resumption runs no program."),
            [program]);

        DropResult();

        // A walk that stopped or finished has no record any more. The record of any other machine is for its next walk.
        var has = target.Read(storedOn);
        target.Write(storedOn, outer);
        var kept = target.Label();
        target.GoToWhen(WordMasks.AnyBitSet(target, has), false, kept);
        foreach (var machine in Machines()) target.GoToWhen(Runs(program, machine), true, kept);

        form.WriteGiveUp(resumable, named, target, chosen.Parameters);
        target.Mark(kept);

        target.Return(null);
        target.End();
    }

    // The record is the one of the walk that runs. Its machine forgets it because it may be started again.
    private void WriteFinish(ISuspensionForm form, IReadOnlyList<ApiMethod> resumable, FormChoice chosen)
    {
        var target = _build.Target;
        var storedOn = _carriedOn
                        ?? throw new EmissionException("This build has no Suspension form and no machine finishes.");

        target.Begin(_finishes!);
        var none = target.Label();
        var free = target.Label();
        var named = target.Read(storedOn);
        target.GoToWhen(WordMasks.AnyBitSet(target, named), false, none);
        target.Write(storedOn, target.Constant(WordMasks.Word, 0));
        var program = Recovered(Suspensions.ProgramWord);
        var machine = Recovered(Suspensions.FirstInputWord);
        foreach (var runs in Machines())
        {
            var other = target.Label();
            target.GoToWhen(Runs(program, runs), false, other);
            WriteCell(
                WordMasks.Sum(target, machine, target.Constant(WordMasks.Word, runs.Machine!.Record)),
                target.Constant(WordMasks.Word, 0));
            target.GoTo(free);
            target.Mark(other);
        }

        target.Mark(free);
        form.WriteGiveUp(resumable, named, target, chosen.Parameters);
        target.Mark(none);
        target.Return(null);
        target.End();

        return;

        MeaningValue Recovered(int word) =>
            form.WriteRecover(
                resumable,
                Family(Requirement.Store, AddressableLocations, null),
                named,
                word,
                target,
                chosen.Parameters);
    }

    private IEnumerable<MeaningProgram> Machines()
    {
        return _programs.Values.Where(program => program.Machine is not null).OrderBy(program => program.Id);
    }

    private MeaningValue Runs(MeaningValue named, MeaningProgram program)
    {
        var target = _build.Target;

        return target.Compare(
            MeaningRelation.Equal, named, target.Constant(WordMasks.Word, NameOf(program.Id)));
    }

    // A form may keep results on a stack. A result that nobody takes would stay there.
    private void DropResult()
    {
        Serving<IActivationForm>(Requirement.Activation).WriteResult(
            Family(Requirement.Activation, ActivationRecords, null)[ActivationRoutines.TakeResult],
            Family(Requirement.Store, AddressableLocations, null),
            _build.Target.Constant(WordMasks.Word, Suspensions.NothingReturnsTo),
            _build.Target,
            _build.Description.Of(Requirement.Activation).Parameters);
    }

    private void WriteTakeMachine(ApiMethod takes)
    {
        _build.Target.Begin(takes);
        _build.Target.Return(null);
        _build.Target.End();
    }
}
