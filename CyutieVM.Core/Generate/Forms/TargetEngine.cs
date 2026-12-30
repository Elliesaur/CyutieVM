using AsmResolver.DotNet;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Chooses which engine to use for one build.</summary>
internal static class TargetEngine
{
    public static ITargetEngine For(
        CompileOptions options, ModuleDefinition module, bool concurrently, HostObjectTypes? held = null)
    {
        return Emits(options)
            ? new DescriptionEngineAdapter(ModuleFacts.Scan(module).Entered(concurrently), options, held ?? HostObjectTypes.None)
            : new RuntimeEngineAdapter(options.Seed, options.ReachesALevel, !concurrently);
    }

    public static bool Emits(CompileOptions options)
    {
        return options.StoredEngine is EngineChoice.Generated;
    }

    public static bool HasObjectHolders(CompileOptions options)
    {
        return options.StoredEngine is EngineChoice.Generated && !options.ReachesALevel;
    }

    /// <summary>
    ///     Determines whether the requested engine reports each knob of the written runtime that it does not honour.
    /// </summary>
    public static bool ReportsKnobs(CompileOptions options)
    {
        return options.StoredEngine is EngineChoice.Generated;
    }

    public static bool MatchesHostHandlerExit(CompileOptions options)
    {
        return options.StoredEngine is EngineChoice.Generated;
    }

    /// <summary>
    ///     Determines whether the requested engine ships with branch identities built from each site's key.
    /// </summary>
    public static bool DrawsIdentities(CompileOptions options)
    {
        return options.StoredEngine is EngineChoice.Generated;
    }

    public static bool EntersMethodsAtLevel(CompileOptions options)
    {
        return options.StoredEngine is not EngineChoice.Generated;
    }

    /// <summary>
    ///     Determines whether the requested engine makes a level by protecting the output beneath it again.
    /// </summary>
    public static bool ReinputsLevels(CompileOptions options)
    {
        return options.StoredEngine is EngineChoice.Generated;
    }

    /// <summary>Returns the written runtime for a lowering that writes host code.</summary>
    public static ITargetEngine Runtime(ulong seed)
    {
        return new RuntimeEngineAdapter(seed);
    }
}
