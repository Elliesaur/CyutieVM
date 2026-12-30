using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Records whether a module may use the framework's monitor.</summary>
internal static class MonitorLocks
{
    private static readonly ConditionalWeakTable<ModuleDefinition, object> Allowed = new();

    public static bool Decide(RewriteContext context)
    {
        if (context.Options.FeedsNextLevel || context.Options.ReadsLevelOutput) return false;

        Allowed.AddOrUpdate(context.Module, Allowed);

        return true;
    }

    public static bool Holds(ModuleDefinition module)
    {
        return Allowed.TryGetValue(module, out _);
    }
}
