using CyutieVM.Core;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.EGraph.Rules;
using CyutieVM.Core.Protection.Encoding;
using CyutieVM.Core.Values;
using Xunit;

namespace CyutieVM.Tests;

public sealed class HashedEqualityTests
{
    [Fact]
    public void AnEqualityAgainstANumberIsHashed()
    {
        Assert.Single(Matches(Value.I64(42)));
    }

    // The handle of a pooled string is made by the host and has no value to fold.
    [Fact]
    public void AnEqualityAgainstAPooledStringIsLeftAlone()
    {
        Assert.Empty(Matches(Value.Ref(0x4000)));
    }

    private static List<RuleMatch> Matches(Value literal)
    {
        var graph = new EGraph();
        var effect = graph.Add(new ENode(ENodeOp.Effect, []));
        var compared = graph.Add(new ENode(ENodeOp.Param, [], aux: 0));
        graph.Add(new ENode(ENodeOp.Cmp, [compared, graph.AddConst(literal), effect], aux: CmpKind.Equal));

        return [.. new HashedEqualityRule(KeySchedule.Development, methodProgramIndex: 0, budget: 8).Search(graph)];
    }
}
