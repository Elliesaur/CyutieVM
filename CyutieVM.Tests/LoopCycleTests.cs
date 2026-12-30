using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;
using Xunit;

namespace CyutieVM.Tests;

public sealed class LoopCycleTests
{
    private static readonly MeaningValue Condition = new(0, LifetimeClass.Temporary, WordMasks.Word);

    [Fact]
    public void BottomTestedLoopExitIsOutside()
    {
        // The layout of a lifted `for` loop. The edges back from the moves span the exit although control never returns
        // to it.
        var program = BottomTested(0, invokesFromBody: false);

        Assert.Equal([0, 1, 1, 1, 0, 0, 0, 1], LoopDepths.Of(program));
    }

    [Fact]
    public void OperationInTwoLoopsIsTwoDeep()
    {
        var program = new MeaningProgram
        {
            Id = 0,
            Operations =
            [
                Plain(MeaningEffect.Add),
                Plain(MeaningEffect.Add),
                Plain(MeaningEffect.Add),
                Test(2),
                Test(1),
                Plain(MeaningEffect.Return)
            ]
        };

        Assert.Equal([0, 1, 2, 2, 1, 0], LoopDepths.Of(program));
    }

    [Fact]
    public void ProgramCalledAfterLoopRunsOnce()
    {
        var repeated = LoopDepths.Repeated([BottomTested(0, invokesFromBody: false), Leaf(1)]);

        Assert.DoesNotContain(1, repeated);
    }

    [Fact]
    public void ProgramCalledInLoopRepeats()
    {
        var repeated = LoopDepths.Repeated(
            [BottomTested(0, invokesFromBody: true), Invoking(1, 2), Leaf(2)]);

        Assert.Equal([1, 2], repeated.Order());
    }

    [Fact]
    public void RecursiveProgramRepeats()
    {
        var repeated = LoopDepths.Repeated([Invoking(0, 1), Invoking(1, 1)]);

        Assert.Equal([1], repeated.Order());
    }

    [Fact]
    public void AProgramAHostCallEntersRepeats()
    {
        MeaningProgram caller = new()
        {
            Id = 0,
            Operations =
            [
                new MeaningOp { Effect = MeaningEffect.Cross, Enters = 1 },
                new MeaningOp { Effect = MeaningEffect.Return }
            ]
        };

        Assert.Equal([1], LoopDepths.Repeated([caller, Leaf(1)]).Order());
    }

    private static MeaningProgram BottomTested(int id, bool invokesFromBody)
    {
        return new MeaningProgram
        {
            Id = id,
            Operations =
            [
                Jump(MeaningEffect.Add, 6),
                invokesFromBody ? Invoke(1) : Plain(MeaningEffect.Add),
                Jump(MeaningEffect.Add, 7),
                Test(1),
                invokesFromBody ? Plain(MeaningEffect.Add) : Invoke(1),
                Plain(MeaningEffect.Return),
                Jump(MeaningEffect.Write, 3),
                Jump(MeaningEffect.Write, 3)
            ]
        };
    }

    private static MeaningProgram Invoking(int id, int callee)
    {
        return new MeaningProgram
        {
            Id = id,
            Operations = [Invoke(callee), Plain(MeaningEffect.Return)]
        };
    }

    private static MeaningProgram Leaf(int id)
    {
        return new MeaningProgram { Id = id, Operations = [Plain(MeaningEffect.Add), Plain(MeaningEffect.Return)] };
    }

    private static MeaningOp Invoke(int callee)
    {
        return new MeaningOp { Effect = MeaningEffect.Invoke, Callee = callee };
    }

    private static MeaningOp Plain(MeaningEffect effect)
    {
        return new MeaningOp { Effect = effect };
    }

    private static MeaningOp Test(int target)
    {
        return new MeaningOp { Effect = MeaningEffect.Compare, Control = new MeaningControl([(target, Condition, true)]) };
    }

    private static MeaningOp Jump(MeaningEffect effect, int target)
    {
        return new MeaningOp { Effect = effect, Control = new MeaningControl([(target, null, true)]) };
    }
}
