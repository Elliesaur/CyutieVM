using CyutieVM.Core.EGraph;
using CyutieVM.Core.Protection.Encoding;
using CyutieVM.Core.Protection.Mba;

namespace CyutieVM.Core.Compile.Shaping.Blocks;

internal sealed class BlockShaping
{
    private readonly HashedEqualityPass? _equalities;
    private readonly IReadOnlyList<IGraphExpansion> _expansions;
    private readonly bool _optimize;

    private BlockShaping(
        bool optimize, IReadOnlyList<IGraphExpansion> expansions, HashedEqualityPass? equalities)
    {
        _optimize = optimize;
        _expansions = expansions;
        _equalities = equalities;
    }

    public static BlockShaping For(CompileOptions options, bool encodesConstants = false)
    {
        var hardening = options.Extraction == ExtractionPolicy.Hardening && !options.DisableOptimization;

        // The expansions form one list because each adds a second shape of a value to its class. The optional linear
        // mixed boolean arithmetic comes first. Constant encoding comes last to make each read the program's own
        // literals.
        IReadOnlyList<IGraphExpansion> expansions = hardening
            ?
            [
                .. options.LinearRewrites
                    ? (IGraphExpansion[])
                    [new MbaHardeningPass(options.Keys, options.MbaBudget), new NarrowHardeningPass(options.MbaBudget)]
                    : [],
                .. encodesConstants
                    ? (IGraphExpansion[]) [new ConstantEncodingPass(options.Keys, options.ConstantEncodingBudget)]
                    : []
            ]
            : [];

        return new BlockShaping(
            !options.DisableOptimization,
            expansions,
            hardening ? new HashedEqualityPass(options.Keys, options.HashedEqualityBudget) : null);
    }

    public static BlockShaping? ForEncodingOnly(CompileOptions options)
    {
        if (options.Extraction != ExtractionPolicy.Hardening || options.DisableOptimization) return null;

        return new BlockShaping(
            false, [new ConstantEncodingPass(options.Keys, options.ConstantEncodingBudget)], null);
    }

    public bool Aims => _equalities is not null;

    public void Shape(
        EGraph.EGraph graph, int methodProgramIndex, IReadOnlySet<EClassId>? aimedAt = null)
    {
        if (_optimize)
            Compiler.Saturate(graph);
        else
            graph.Rebuild();

        foreach (var expansion in _expansions) expansion.Run(graph, methodProgramIndex);

        _equalities?.Run(graph, methodProgramIndex, aimedAt);
    }
}
