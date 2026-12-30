using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;

namespace CyutieVM.Core.Generate.Lift;

/// <summary>Returns the one block a protected extent is entered through.</summary>
internal static class GuardedEntry
{
    /// <summary>Returns the block of one protected extent that dominates every other block in it.</summary>
    public static Block Of(EchoCfg cfg, IReadOnlyList<Block> guarded)
    {
        foreach (var candidate in guarded)
        {
            var dominates = true;
            foreach (var block in guarded)
                if (!cfg.Dominators.Dominates(candidate, block))
                {
                    dominates = false;

                    break;
                }

            if (dominates)
                return candidate;
        }

        throw new MeaningLiftRefusal(
            "A protected region is entered at more than one of its own blocks. No block of it can add in place what "
            + "its receiver reads.");
    }
}
