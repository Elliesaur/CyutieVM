using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Generate.Lift;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Values;
using Xunit;

namespace CyutieVM.Tests;

public sealed class ConversionTypeTests
{
    private static readonly SsaVariable Local = new(false, 0);

    [Fact]
    public void NarrowingIntoAHomeOfWordsStillNarrows()
    {
        // Both runs define the same local and the first writes a whole word. The home the second narrows into is
        // therefore a word wide.
        var program = new MeaningAssembler().Assemble(new LiftedMethod
        {
            Id = 0,
            Stretches = [Whole(new LiftedExit.Goes(1)), Narrowed()],
            Homed = new HashSet<SsaVariable> { Local },
            Receives = 1,
            Faults = FaultChains.Raised,
            HostCalls = new NoHostCalls()
        });

        var narrowing = Assert.Single(program.Operations, operation => operation.Effect is MeaningEffect.Convert);
        Assert.Equal(64, narrowing.Result?.Type.Bits);
        Assert.Equal(new MeaningType(32, true, false, false), narrowing.ConvertsTo);
    }

    private static LiftedStretch Whole(LiftedExit exit)
    {
        var graph = new EGraph();
        var received = new ENode(ENodeOp.Param, []);
        var eclass = graph.Add(received);

        return new LiftedStretch
        {
            Graph = graph,
            Schedule = [received],
            Choices = new Dictionary<EClassId, ENode> { [eclass] = received },
            Leaves = new Dictionary<SsaValue, EClassId> { [Version(0)] = eclass },
            Exit = exit
        };
    }

    private static LiftedStretch Narrowed()
    {
        var graph = new EGraph();
        var received = new ENode(ENodeOp.Param, []);
        var word = graph.Add(received);
        var narrowed = new ENode(ENodeOp.Truncate, [word], aux: TruncateAux.Pack(32, true));
        var eclass = graph.Add(narrowed);

        return new LiftedStretch
        {
            Graph = graph,
            Schedule = [received, narrowed],
            Choices = new Dictionary<EClassId, ENode> { [word] = received, [eclass] = narrowed },
            Leaves = new Dictionary<SsaValue, EClassId> { [Version(1)] = eclass },
            Exit = new LiftedExit.Completes(eclass)
        };
    }

    private static SsaValue Version(int id)
    {
        return new SsaValue(id, Local, null!, SsaDefKind.Assignment);
    }

    private sealed class NoHostCalls : IHostCallReader
    {
        public string? NameOf(int hostCall)
        {
            return null;
        }

        public bool ReturnsReference(int hostCall)
        {
            return false;
        }

        public IReadOnlyList<bool>? HostObjectFlags(int hostCall, IReadOnlyList<MeaningValue> operands)
        {
            return null;
        }

        public int? Entering(int hostCall)
        {
            return null;
        }
    }
}
