using CyutieVM.Core.EGraph.Rules;

namespace CyutieVM.Core.Compile;

internal sealed partial class Compiler
{
    private static readonly IRewriteRule[] AlgebraicRules =
    [
        new ConstFoldRule(),
        new AddZeroRule(),
        new MulIdentityRule(),
        new MulZeroRule(),
        new SubSelfRule(),
        new MulToShiftRule(),
        // Both rules rewrite toward one normal form to make equal sums and products merge. They only rewrite one way
        // and converge without trying every parenthesization.
        new CommuteRule(),
        new ReassociateRule(),
        // Each identity is exact and shrinking. There is no shift identity because (x<<k)>>k is not safe with a logical
        // Shr.
        new AndSelfRule(),
        new OrSelfRule(),
        new XorSelfRule(),
        new AndZeroRule(),
        new OrZeroRule(),
        new XorZeroRule(),
        new DoubleNotRule(),
        // The comparisons are all signed because unsigned ones are already lowered to signed ones. There is no negation
        // normalization because >=, <= and != have no e-node.
        new CmpEqualCommuteRule(),
        new CmpOrderSwapRule(),
        // Drops a Truncate of a value already truncated to the same width and signedness.
        new TruncateIdempotentRule()
    ];

    /// <summary>Runs every rewrite family over the graph until a round neither merges nor adds a class.</summary>
    internal static void Saturate(EGraph.EGraph graph)
    {
        const int maxRounds = 32;
        var previous = -1;
        var lastNodes = 0L;
        for (var round = 0; round < maxRounds; round++)
        {
            // Stops early when the graph is at the ceiling or would reach it at the last round's growth rate.
            long nodes = NodeCount(graph);
            if (nodes >= MaxSaturationNodes) break;
            if (lastNodes > 0 && nodes > lastNodes && nodes * nodes / lastNodes >= MaxSaturationNodes) break;

            lastNodes = nodes;

            foreach (var rule in AlgebraicRules)
            foreach (var match in rule.Search(graph).ToList())
                rule.Apply(graph, match);
            graph.Rebuild();

            var count = graph.Classes().Count;
            if (count == previous) break;
            previous = count;
        }
    }
}
