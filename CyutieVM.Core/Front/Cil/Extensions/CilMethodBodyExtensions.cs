using AsmResolver.DotNet.Code.Cil;

namespace CyutieVM.Core.Front.Cil.Extensions;

internal static class CilMethodBodyExtensions
{
    /// <summary>Declares a local in the body and sets InitLocals.</summary>
    public static CilLocalVariable Declare(this CilMethodBody body, CilLocalVariable local)
    {
        body.LocalVariables.Add(local);
        body.InitializeLocals = true;

        return local;
    }

    /// <summary>Declares several locals in the body and sets InitLocals.</summary>
    public static void Declare(this CilMethodBody body, IEnumerable<CilLocalVariable> locals)
    {
        foreach (var local in locals) body.Declare(local);
    }

    public static void SizeBranches(this CilMethodBody body)
    {
        body.Instructions.ExpandMacros();
        body.Instructions.OptimizeMacros();
    }
}
