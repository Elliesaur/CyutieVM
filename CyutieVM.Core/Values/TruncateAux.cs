using CyutieVM.Core.Front.Cil;

namespace CyutieVM.Core.Values;

/// <summary>
///     Packs the width and signedness of a <see cref="EGraph.ENodeOp.Truncate" /> node into the <c>Aux</c> of an
///     <see cref="EGraph.ENode" />.
/// </summary>
internal static class TruncateAux
{
    /// <summary>Puts the signedness in bit zero and the width above it.</summary>
    public static int Pack(int widthBits, bool signed)
    {
        return widthBits is 8 or 16 or 32
            ? (widthBits << 1) | (signed ? 1 : 0)
            : throw new UnsupportedIlException(null,
                $"Truncate width {widthBits} is not one of the supported narrow widths (8/16/32).");
    }

    public static (int widthBits, bool signed) Unpack(int aux)
    {
        return (aux >> 1, (aux & 1) != 0);
    }
}
