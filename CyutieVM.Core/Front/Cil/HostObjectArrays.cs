using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Records whether a module's arrays of objects are the host's. This needs an engine with holders for the module's
///     objects and no level compiled over the output.
/// </summary>
internal static class HostObjectArrays
{
    private static readonly ConditionalWeakTable<ModuleDefinition, object> Hosted = new();

    /// <summary>Decides whether the module's arrays of objects are the host's and records it.</summary>
    public static bool Decide(RewriteContext context)
    {
        // A level compiled over this output refuses the entry the host finds an object's class through.
        if (!TargetEngine.HasObjectHolders(context.Options) || context.Options.FeedsNextLevel
            || context.Options.ReadsLevelOutput)
            return false;

        Hosted.AddOrUpdate(context.Module, Hosted);

        return true;
    }

    public static bool Holds(ModuleDefinition module)
    {
        return Hosted.TryGetValue(module, out _);
    }
}
