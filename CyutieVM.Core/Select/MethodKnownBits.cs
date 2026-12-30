using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Passes.Analyses;
using CyutieVM.Core.Select.Lowering;

namespace CyutieVM.Core.Select;

/// <summary>Describes the bits of each value of a method that are known at build time.</summary>
internal sealed class MethodKnownBits
{
    private readonly IReadOnlyDictionary<SsaValue, (ulong Zero, ulong One)> _bits;

    private MethodKnownBits(IReadOnlyDictionary<SsaValue, (ulong Zero, ulong One)> bits)
    {
        _bits = bits;
    }

    public ulong ZeroOf(SsaValue value)
    {
        return _bits.TryGetValue(value, out var known) ? known.Zero : 0UL;
    }

    public (ulong Zero, ulong One) Of(SsaValue value)
    {
        return _bits.TryGetValue(value, out var known) ? known : (0UL, 0UL);
    }

    public static MethodKnownBits Compute(SsaContext ssa, IReadOnlyDictionary<Block, BlockCode> blockCodes)
    {
        var facts = new SsaSolver<(ulong Zero, ulong One)>(ssa, new KnownBitsFlow(blockCodes)).Solve();

        Dictionary<SsaValue, (ulong Zero, ulong One)> proved = [];
        foreach (var (value, known) in facts.All)
            if ((known.Zero | known.One) != 0 && !(value.IsPhi && ssa.IsDead(value)))
                proved[value] = known;

        return new MethodKnownBits(proved);
    }
}
