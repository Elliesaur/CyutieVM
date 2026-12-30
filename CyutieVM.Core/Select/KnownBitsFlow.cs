using CyutieVM.Core.EGraph;
using CyutieVM.Core.EGraph.Extraction;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Passes.Analyses;
using CyutieVM.Core.Select.Lowering;

namespace CyutieVM.Core.Select;

internal sealed class KnownBitsFlow : ISsaAnalysis<(ulong Zero, ulong One)>
{
    public KnownBitsFlow(IReadOnlyDictionary<Block, BlockCode> blockCodes)
    {
        Transfers = [.. blockCodes.Values.Select(code => new BlockTransfer(code))];
    }

    public (ulong Zero, ulong One) Top => (0UL, 0UL);

    public IReadOnlyList<ISsaTransfer<(ulong Zero, ulong One)>> Transfers { get; }

    public (ulong Zero, ulong One) Meet((ulong Zero, ulong One) left, (ulong Zero, ulong One) right)
    {
        return (left.Zero & right.Zero, left.One & right.One);
    }

    public bool Equal((ulong Zero, ulong One) left, (ulong Zero, ulong One) right)
    {
        return left == right;
    }

    public bool Grows((ulong Zero, ulong One) held, (ulong Zero, ulong One) next)
    {
        return (held.Zero & ~next.Zero) == 0 && (held.One & ~next.One) == 0;
    }

    private sealed class BlockTransfer : ISsaTransfer<(ulong Zero, ulong One)>
    {
        private readonly BlockCode _code;

        public BlockTransfer(BlockCode code)
        {
            _code = code;
            Reads = [.. code.Inputs.Keys];
        }

        public IReadOnlyCollection<SsaValue> Reads { get; }

        public void Run(SsaFacts<(ulong Zero, ulong One)> facts)
        {
            Dictionary<EClassId, (ulong Zero, ulong One)> seeds = [];
            foreach (var (value, cid) in _code.Inputs)
                if (facts.All.TryGetValue(value, out var known))
                    seeds[cid] = known;

            var bits = ClassKnownBits.Compute(_code.Graph, seeds);
            foreach (var (value, cid) in _code.Outputs)
            {
                // A phi gets its value from the solver's merge and not from this block.
                if (value.IsPhi) continue;

                facts.Set(value, bits.Of(cid));
            }
        }
    }
}
