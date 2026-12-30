using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit;

// The half of `ProgramDriver` that keeps temporaries on the run above the frame.
internal sealed partial class ProgramDriver
{
    private readonly Dictionary<int, OperandStackPlan> _stackPlans = [];
    private readonly Dictionary<int, (int Pushed, int Copies, int Swaps, int Resting)> _stackCounts = [];
    private readonly Dictionary<MeaningValue, MeaningValue> _peeked = [];
    private OperandStackPlan? _stackPlan;
    private OperandStackStep? _stackStep;
    private bool _copied;
    private bool _swapped;
    private bool _pushedResult;

    private IPushesTemporaries? Pushing()
    {
        return _catalog.Find(Requirement.Store, _build.Description.Of(Requirement.Store).Form) as IPushesTemporaries;
    }

    private OperandStackPlan? Plan(MeaningProgram program)
    {
        if (Pushing() is not { } pushing || _names || _executes.Contains(program.Id) || Unpushable(program))
            return null;

        var parameters = _build.Description.Of(Requirement.Store).Parameters;

        return OperandStackPlan.Of(
            program,
            program.Blocks(),
            pushing.HeightOf(parameters),
            pushing.CopiesIn(parameters),
            pushing.SwapsIn(parameters));
    }

    private void Planned(MeaningProgram program, OperandStackPlan? plan)
    {
        if (Pushing() is null) return;

        var resting = _valuePlacements.Values.Count(placement => placement.Value.Lifetime is LifetimeClass.Temporary);
        if (plan is null)
        {
            _stackCounts[program.Id] = (0, 0, 0, resting);

            return;
        }

        _stackPlans[program.Id] = plan;
        _stackCounts[program.Id] = (plan.Pushed, plan.Copies, plan.Swaps, resting);
    }

    private static bool Unpushable(MeaningProgram program)
    {
        return program.Suspends
               || program.Regions.Any(region => region.Filter is not null)
               || program.Operations.Any(
                   operation => operation.Filtering
                                || operation.Effect is MeaningEffect.Suspend or MeaningEffect.Resume);
    }

    private long HeightOf(int program)
    {
        return _stackPlans.TryGetValue(program, out var plan) ? plan.Height : 0;
    }

    private void TakeStep(int position)
    {
        _peeked.Clear();
        _copied = false;
        _swapped = false;
        _pushedResult = false;
        _stackStep = _stackPlan?.StepAt(position);
    }

    private MeaningValue? Peek(MeaningValue value)
    {
        if (_stackStep is not { } step || !step.Reads.TryGetValue(value, out var at)) return null;
        if (_peeked.TryGetValue(value, out var word)) return word;

        var pushing = Pushing()
                      ?? throw new EmissionException("The plan pushes values and the Store form has no run for them.");

        var target = _build.Target;
        if (step.SwapOf is { } newest && !_swapped)
        {
            _swapped = true;
            pushing.WriteSwap(target, newest);
        }

        if (step.CopyOf is { } original && !_copied)
        {
            _copied = true;
            pushing.WritePush(target, original + 1, pushing.WritePeek(target, original, 0));
        }

        word = pushing.WritePeek(target, at.Slot, at.Depth);
        _peeked[value] = word;
        if (_peeked.Count == step.Reads.Count) pushing.WriteDrop(target, step.Drops);

        return word;
    }

    private bool Push(MeaningValue value, MeaningValue word)
    {
        if (_stackStep is not { Pushes: { } pushes } step || !ReferenceEquals(pushes, value)) return false;

        if (_peeked.Count != step.Reads.Count)
            throw new EmissionException(
                "An operation pushes its result before it has read every value the plan pushed for it.");

        (Pushing() ?? throw new EmissionException("The plan pushes values and the Store form has no run for them."))
            .WritePush(_build.Target, step.PushSlot, word);

        _pushedResult = true;

        return true;
    }

    private void FinishStep()
    {
        if (_stackStep is not { } step) return;

        if (_peeked.Count == step.Reads.Count && (step.Pushes is null || _pushedResult)) return;

        throw new EmissionException(
            $"The {_writing?.Operations[_at].Effect} at operation {_at} does not read and write the run as planned.");
    }
}
