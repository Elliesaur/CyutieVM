using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.Shaping.Engine;

internal static class WholeLocals
{
    public static bool IsWhole(CilLocalVariable local)
    {
        return local.VariableType.ElementType is ElementType.I4 or ElementType.U4 or ElementType.I8 or ElementType.U8;
    }

    public static bool IsWide(CilLocalVariable local)
    {
        return local.VariableType.ElementType is ElementType.I8 or ElementType.U8;
    }
}
