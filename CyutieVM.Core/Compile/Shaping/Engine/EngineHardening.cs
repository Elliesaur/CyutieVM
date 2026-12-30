using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.Options;
using CyutieVM.Core.Compile.ParserTricks.Numbers;

namespace CyutieVM.Core.Compile.Shaping.Engine;

internal sealed record EngineHardening
{
    public bool Expands { get; init; }

    /// <summary>Gets how many sites of one body an operator is rewritten at in one pass.</summary>
    public int OperatorSites { get; init; }

    /// <summary>Gets how many constants of one body are encoded in one pass.</summary>
    public int ConstantSites { get; init; }

    public IReadOnlyList<NumberTrick> NumberTricks { get; init; } = [];

    public int Generations { get; init; } = 1;

    /// <summary>Gets how many of a hundred always taken edges are written behind a predicate.</summary>
    public int OpaqueEdges { get; init; }

    /// <summary>Gets how many blocks of one body are written twice.</summary>
    public int Dispersal { get; init; }

    public int NonlinearPercent { get; init; } = 30;

    public int EncodedPercent { get; init; } = 2;

    public FoldableForms Foldable { get; init; } = new();

    public RewriteTally Tally { get; init; } = new();

    public static EngineHardening Of(RuntimeNeeds needs)
    {
        return new EngineHardening
        {
            Expands = needs.Hardening,
            OperatorSites = needs.MbaBudget,
            ConstantSites = needs.ConstantEncodingBudget,
            NumberTricks = needs.NumberTricks,
            Generations = Math.Max(1, needs.RoundTripPasses),
            OpaqueEdges = needs.OpaqueEdges,
            Dispersal = needs.Dispersal,
            Foldable = needs.Foldable
        };
    }
}
