using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Analysis;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Boundary;
using CyutieVM.Core.Vm.Syscalls;
using Xunit;

namespace CyutieVM.Tests;

public sealed class SteeringValuesTests
{
    private const long Tag = 0x725E4A77E132481;

    private static readonly IReadOnlySet<long> Tags = new HashSet<long> { Tag };

    private int _next;

    [Fact]
    public void ConstantInAnAddressSteersThroughACall()
    {
        // The callee reads at its parameter. The sum the caller passes therefore decides where it reads.
        var place = Value();
        var added = Constant(0x123456789);
        var callee = Program(1, [place], Operation(MeaningEffect.Read, Value(), place));
        var address = Value();
        var caller = Program(
            0, [], Operation(MeaningEffect.Add, address, Constant(8), added),
            new MeaningOp { Effect = MeaningEffect.Invoke, Callee = 1, Operands = [address] });

        Assert.Contains(added, SteeringValues.Of([caller, callee], Tags));
    }

    [Fact]
    public void ConstantOfAnIndexHeldInRangeDoesNotSteer()
    {
        var mixed = Value();
        var index = Value();
        var mixing = Constant(0x5650DC21646D430D);
        var program = Program(
            0, [], Operation(MeaningEffect.Multiply, mixed, Value(), mixing),
            Operation(MeaningEffect.And, index, mixed, Constant(7)),
            Operation(MeaningEffect.Read, Value(), index));

        Assert.DoesNotContain(mixing, SteeringValues.Of([program], Tags));
    }

    [Fact]
    public void HashOfATestSteersAndItsInputDoesNot()
    {
        var input = Value();
        var product = Value();
        var hashed = Value();
        var factor = Constant(0x5650DC21646D430D);
        var addend = Constant(0x51B85B5DB2F587B9);
        var program = Program(
            0, [], new MeaningOp { Effect = MeaningEffect.Invoke, Callee = 0, Result = input },
            Operation(MeaningEffect.Add, hashed, input, addend),
            new MeaningOp
            {
                Effect = MeaningEffect.Compare, Relation = MeaningRelation.Equal, Result = Value(),
                Operands = [hashed, Constant(0x4DB85B5DB2F587B8)]
            },
            Operation(MeaningEffect.Multiply, product, input, factor));

        var steering = SteeringValues.Of([program], Tags);

        Assert.Contains(addend, steering);
        Assert.DoesNotContain(factor, steering);
    }

    [Fact]
    public void TypeTagSteersWhereItIsOnlyStored()
    {
        var tag = Constant(Tag);
        var data = Constant(0x282493C594DC8F4B);
        var place = Value();
        var program = Program(
            0, [], Operation(MeaningEffect.Write, null, place, tag), Operation(MeaningEffect.Write, null, place, data));

        var steering = SteeringValues.Of([program], Tags);

        Assert.Contains(tag, steering);
        Assert.DoesNotContain(data, steering);
    }

    [Fact]
    public void NumberThatOnlyPicksAPathIsNoNumberOfTheProgram()
    {
        // The factor comes from a callee like the one of the routine that picks a path.
        var held = Constant(0x5650DC21646D430D);
        var factor = Program(1, [], new MeaningOp { Effect = MeaningEffect.Return, Operands = [held] });
        var drawn = Value();
        var multiplied = Value();
        var picks = Program(
            0, [], new MeaningOp
            {
                Effect = MeaningEffect.Cross, HostCall = Boundaries.InitialisesOnce, Result = drawn,
                Operands = [Constant((long)TypeInitializerOp.Draw), Constant(0)]
            },
            new MeaningOp { Effect = MeaningEffect.Invoke, Callee = 1, Result = multiplied },
            Operation(MeaningEffect.Multiply, Value(), drawn, multiplied));

        Assert.Contains(held, SteeringValues.Of([picks, factor], Tags));
    }

    private MeaningValue Value()
    {
        return new MeaningValue(_next++, LifetimeClass.Temporary, WordMasks.Word);
    }

    private MeaningValue Constant(long bits)
    {
        return new MeaningValue(_next++, WordMasks.Word, bits);
    }

    private static MeaningOp Operation(MeaningEffect effect, MeaningValue? result, params MeaningValue[] operands)
    {
        return new MeaningOp { Effect = effect, Result = result, Operands = operands };
    }

    private static MeaningProgram Program(
        int id, IReadOnlyList<MeaningValue> parameters, params MeaningOp[] operations)
    {
        return new MeaningProgram { Id = id, Parameters = parameters, Operations = operations };
    }
}
