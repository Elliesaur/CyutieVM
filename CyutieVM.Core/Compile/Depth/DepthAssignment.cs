using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Injection;

namespace CyutieVM.Core.Compile.Depth;

/// <summary>Determines which methods a build places at a level and which it refuses to place.</summary>
internal sealed class DepthAssignment
{
    private DepthAssignment(
        IReadOnlyDictionary<MethodDefinition, int> granted, IReadOnlyList<DepthRefusal> refused)
    {
        Levels = granted;
        RefusedMethods = refused;
    }

    public IReadOnlyDictionary<MethodDefinition, int> Levels { get; }

    public IReadOnlyList<DepthRefusal> RefusedMethods { get; }

    public static DepthAssignment Resolve(
        ModuleDefinition module,
        IReadOnlyDictionary<MethodDefinition, int> requested,
        MethodDefinition? entry,
        IReadOnlySet<MethodDefinition>? selection = null,
        int baseDepth = 0,
        bool entered = true)
    {
        var granted = new Dictionary<MethodDefinition, int>(ReferenceEqualityComparer.Instance);
        var refused = new List<DepthRefusal>();

        foreach (var (method, level) in requested)
        {
            // Zero means no request and is not reported as a refusal.
            if (level == 0) continue;

            if (level < 0)
            {
                refused.Add(new DepthRefusal(method, level, BelowFloorMessage(method, level)));
                continue;
            }

            // A level at or below the base depth is not a request.
            if (level <= baseDepth) continue;

            if (!entered)
            {
                refused.Add(new DepthRefusal(method, level, NoEntryReason(method, level)));
                continue;
            }

            if (ReferenceEquals(method, entry))
            {
                refused.Add(new DepthRefusal(method, level, EntryPoint(method)));
                continue;
            }

            if (selection is not null && !selection.Contains(method))
            {
                refused.Add(new DepthRefusal(method, level, NotSelectedMessage(method, level)));
                continue;
            }

            if (!EntryWrapperEmitter.CanWrap(method))
            {
                refused.Add(new DepthRefusal(method, level, NoWrapperReason(method, level)));
                continue;
            }

            // An async or iterator method is placed together with its state machine. It is refused if the module does
            // not declare that type.
            if (StateMachinePlacement.Starts(method))
            {
                if (StateMachinePlacement.MachineOf(method, module) is not { } machine)
                {
                    refused.Add(new DepthRefusal(method, level, NoStateMachineReason(method, level)));
                    continue;
                }

                if (StateMachinePlacement.Returns(method, machine))
                {
                    refused.Add(new DepthRefusal(method, level, ReturnsStateMachineReason(method, level)));
                    continue;
                }
            }

            granted[method] = level;
        }

        return new DepthAssignment(granted, refused);
    }

    /// <summary>Moves a granted method the compile could not virtualize into the refusals.</summary>
    public DepthAssignment Dropping(IReadOnlyDictionary<MethodDefinition, string> fallen)
    {
        var granted = new Dictionary<MethodDefinition, int>(ReferenceEqualityComparer.Instance);
        var refused = new List<DepthRefusal>(RefusedMethods);

        foreach (var (method, level) in Levels)
            if (fallen.TryGetValue(method, out var why))
                refused.Add(new DepthRefusal(method, level, FallbackMessage(method, level, why)));
            else
                granted[method] = level;

        return new DepthAssignment(granted, refused);
    }

    private static string NotSelectedMessage(MethodDefinition method, int level)
    {
        return $"'{method.FullName}' requests level {level} but is not in the selection. Select it or drop the level.";
    }

    private static string FallbackMessage(MethodDefinition method, int level, string why)
    {
        return $"'{method.FullName}' requests level {level} but this compile kept it as ordinary "
               + $"IL without a blob address to enter: {why}";
    }

    private static string BelowFloorMessage(MethodDefinition method, int level)
    {
        return $"'{method.FullName}' requests level {level}. A level counts the interpreters between a method and the "
               + "machine and the smallest one is 1.";
    }

    private static string NoEntryReason(MethodDefinition method, int level)
    {
        return $"'{method.FullName}' requests level {level} and runs at the surface because this build's engine nests "
               + "only a whole program. Ask for '--depth' instead or use the written runtime with '--engine bench'.";
    }

    private static string EntryPoint(MethodDefinition method)
    {
        return $"'{method.FullName}' is the module's entry point. Ask for --depth instead because a level on the entry "
               + "point is the whole program at that level.";
    }

    private static string ReturnsStateMachineReason(MethodDefinition method, int level)
    {
        return $"'{method.FullName}' requests level {level} but it is an iterator. The wrapper of a method at a level "
               + "cannot pass its state machine back to the host.";
    }

    private static string NoStateMachineReason(MethodDefinition method, int level)
    {
        return $"'{method.FullName}' requests level {level} but its state machine attribute names a type this module "
               + "does not declare. Its resumption would re-enter at the surface.";
    }

    private static string NoWrapperReason(MethodDefinition method, int level)
    {
        return $"'{method.FullName}' requests level {level} but no wrapper can be written for it. A wrapper cannot "
               + "take a byref, a pointer, an instance receiver, a generic definition or more arguments than the entry "
               + "contract places in registers.";
    }
}
