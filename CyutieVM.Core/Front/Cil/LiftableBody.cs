using AsmResolver.DotNet;
using CyutieVM.Core.Front.Ssa;

namespace CyutieVM.Core.Front.Cil;

internal static class LiftableBody
{
    public static bool Reads(MethodDefinition method, out string? reason)
    {
        reason = HostPointers.Refusal(method);
        if (reason is not null) return false;

        try
        {
            SsaBuilder.Build(EchoCfg.Build(method));
            reason = null;

            return true;
        }
        catch (Exception ex)
        {
            reason = ex.Message;

            return false;
        }
    }

    public static bool Reads(MethodDefinition method)
    {
        return Reads(method, out _);
    }
}
