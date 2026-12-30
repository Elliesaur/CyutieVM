using System.Runtime.CompilerServices;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Select;

/// <summary>Tracks the branches written by this compiler whose outcome was already decided.</summary>
internal static class DecidedBranches
{
    private static readonly object Decision = new();

    private static readonly ConditionalWeakTable<CilInstruction, object> Written = new();

    public static void Record(CilInstruction branch)
    {
        Written.AddOrUpdate(branch, Decision);
    }

    public static bool Decided(CilInstruction? branch)
    {
        return branch is not null && Written.TryGetValue(branch, out _);
    }
}
