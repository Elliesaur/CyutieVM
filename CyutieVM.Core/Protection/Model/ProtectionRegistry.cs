namespace CyutieVM.Core.Protection.Model;

/// <summary>Lists every protection a build could run.</summary>
public static class ProtectionRegistry
{
    /// <summary>The name that selects the engine's readings of the running image.</summary>
    internal const string Integrity = "integrity";

    /// <summary>The name that selects the copies of loops.</summary>
    internal const string Loops = "loops";

    /// <summary>The name that selects the copies that a run picks from.</summary>
    internal const string Paths = "paths";

    /// <summary>The name that selects the traps of anti-debug.</summary>
    internal const string Traps = "traps";

    /// <summary>Describes every protection. Its stages are named but cannot run.</summary>
    /// <returns>The protections with a description of each stage.</returns>
    public static IReadOnlyList<IProtection> Describe()
    {
        return Of(ProtectionStages.Known);
    }

    /// <summary>Makes every protection this build could run.</summary>
    /// <param name="stages">The stages of the protections.</param>
    /// <returns>The protections in the order that breaks a tie between equals.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="stages" /> is <c>null</c>.</exception>
    /// <exception cref="NotSupportedException">
    ///     Occurs when a stage of this compiler's own is not named in <see cref="ProtectionStages.Known" />.
    /// </exception>
    public static IReadOnlyList<IProtection> Of(ProtectionStages stages)
    {
        if (stages is null) throw new ArgumentNullException(nameof(stages));
        if (stages.Missing() is { Count: > 0 } unnamed)
            throw new NotSupportedException(
                $"The stages {string.Join(", ", unnamed)} are not named among the stages a plan is read against. A "
                + "plan aiming at one would be refused before the build that runs it.");

        return
        [
            // Both copy code of the program once every rewrite is done with it.
            new Protection(Loops, ProtectionRank.Observations, ProtectionPhase.Program, false,
                [], []),
            new Protection(Paths, ProtectionRank.Observations, ProtectionPhase.Program, false,
                [], []),

            // The traps belong to anti-debug. A build without it has none.
            new Protection(Traps, ProtectionRank.Observations, ProtectionPhase.Program, false,
                [], []),

            // The program's opaque branch runs after the depth assignment and before anything reads a body.
            new Protection("branch", ProtectionRank.Representation, ProtectionPhase.Program, true,
                [], []),

            // Everything else follows this. A removed property frees its accessor to be renamed and a removed guard
            // makes its exception type unreachable.
            new Protection("erasure", ProtectionRank.Representation, ProtectionPhase.Runtime, false, [],
                stages.Erasure),

            // Runs after the erasure to keep the walk from seeing a property row whose accessor is gone.
            new Protection("dissolution", ProtectionRank.Substrate, ProtectionPhase.Runtime, false, ["erasure"],
                stages.Dissolution),

            // Runs before anything that chooses randomly. A later lift would fold a chosen expansion back and may drop
            // the unreachable arm of an opaque predicate.
            new Protection("shaping", ProtectionRank.Representation, ProtectionPhase.Runtime, false, ["dissolution"],
                stages.Shaping),

            // Runs after the walk. It may run before or after the shaping because a renamed body lifts the same.
            new Protection("naming", ProtectionRank.Representation, ProtectionPhase.Runtime, false,
                ["dissolution"],
                stages.Naming),

            // Runs after shaping because that lift would fold an expansion back. Structure precedes values and the
            // branch follows both because they read bodies for existing constants.
            new Protection("diversification", ProtectionRank.Representation, ProtectionPhase.Runtime, true,
                ["shaping"],
                stages.Diversification),

            // Runs after everything that reads a body because it moves rows. A member is reached by token and never by
            // position.
            new Protection("shuffling", ProtectionRank.Representation, ProtectionPhase.Runtime, false,
                ["shaping", "naming", "diversification"],
                stages.Shuffling),

            // The emission writes these readings itself and no stage is declared here.
            new Protection(Integrity, ProtectionRank.Substrate, ProtectionPhase.Runtime, false,
                ["shuffling"], []),

            // The stages of the caller run last to see the copy as it will ship. They are not repeatable because
            // nothing here knows what running one twice means.
            .. stages.Caller.Count > 0
                ? (IProtection[])
                [
                    new Protection("caller", ProtectionRank.Representation, ProtectionPhase.Runtime, false,
                        ["shuffling"],
                        stages.Caller)
                ]
                : []
        ];
    }
}
