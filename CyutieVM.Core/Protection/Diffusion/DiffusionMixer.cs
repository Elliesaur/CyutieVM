using CyutieVM.Core.EGraph;
using CyutieVM.Core.Select.Sets;

namespace CyutieVM.Core.Protection.Diffusion;

/// <summary>Describes as an expression how one word is folded into a running state.</summary>
internal static class DiffusionMixer
{
    private const int Rise = 13;

    private const int Fall = 7;

    private const int Final = 17;

    public static Term Fold()
    {
        var mixed = Term.Of(ENodeOp.Xor, Term.Reads(true), Term.Reads(false));
        var risen = AddShifted(mixed, ENodeOp.Shl, Rise);
        var fallen = Term.Of(ENodeOp.Xor, risen, Shift(risen, ENodeOp.Shr, Fall));

        return AddShifted(fallen, ENodeOp.Shl, Final);
    }

    private static Term AddShifted(Term term, ENodeOp direction, int distance)
    {
        return Term.Of(ENodeOp.Add, term, Shift(term, direction, distance));
    }

    private static Term Shift(Term term, ENodeOp direction, int distance)
    {
        return Term.Of(direction, term, Term.Literal((ulong)distance));
    }
}
