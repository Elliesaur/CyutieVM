using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Declares which capabilities a requirement's own writer is given. A form above it gets none.</summary>
internal static class WriterCapabilities
{
    /// <summary>Maps each requirement and capability to the writer members that receive its routines.</summary>
    public static IReadOnlyDictionary<Requirement, IReadOnlyDictionary<string, IReadOnlyList<string>>>
        WriterMembers { get; } =
        new Dictionary<Requirement, IReadOnlyDictionary<string, IReadOnlyList<string>>>
        {
            [Requirement.Control] = new Dictionary<string, IReadOnlyList<string>>
            {
                ["redirectable"] = ["WriteStart", "WriteGoTo", "WriteGoToWhen"]
            },
            [Requirement.Activation] = new Dictionary<string, IReadOnlyList<string>>
            {
                ["activation-values"] = ["WriteLive", "WriteHolds"]
            },
            [Requirement.Faults] = new Dictionary<string, IReadOnlyList<string>>
            {
                ["fault-reachable"] =
                [
                    "WriteRaise", "WriteAll", "WriteAccepts", "WriteClear", "WriteCarriesOn",
                    "WriteUnwinding", "WriteLeave", "WriteCrossed"
                ]
            },
            [Requirement.Suspension] = new Dictionary<string, IReadOnlyList<string>>
            {
                ["resumable"] =
                [
                    "WriteSuspend", "WriteSave", "WriteRecover", "WriteResume", "WriteGiveUp",
                    "WriteResumedThrough", "WriteCompletedThrough"
                ]
            },
            [Requirement.Boundary] = new Dictionary<string, IReadOnlyList<string>>
            {
                ["crosses-values"] = ["WriteCross", "WriteEntry"],
                ["host-services"] = ["WriteCross"]
            },
            [Requirement.Identity] = new Dictionary<string, IReadOnlyList<string>>
            {
                ["distinguishes-references"] = ["WriteDistinguish"]
            },
            [Requirement.Readiness] = new Dictionary<string, IReadOnlyList<string>>
            {
                ["stages-regions"] = ["WriteReady"]
            }
        };

    /// <summary>Gets the capabilities of each per-slot requirement that the whole variant threads.</summary>
    public static IReadOnlyDictionary<Requirement, IReadOnlyList<string>> WholeVariants { get; } =
        new Dictionary<Requirement, IReadOnlyList<string>>
        {
            // One position is threaded through the whole variant and each slot passes on what the next one reads.
            [Requirement.Control] = ["holds-a-position", "holds-derived-keys", "opens-derived-keys"]
        };

    /// <summary>Gets the capabilities that the drive's entry uses directly for each requirement.</summary>
    public static IReadOnlyDictionary<Requirement, IReadOnlyList<string>> AtEntry { get; } =
        new Dictionary<Requirement, IReadOnlyList<string>>
        {
            [Requirement.Seed] = ["reaches-blake2s"],
            [Requirement.Masking] = ["opens-derived-words"],
            [Requirement.Control] = ["opens-derived-keys", "holds-derived-keys"]
        };

    /// <summary>Gets each requirement's capabilities that exist only where the engine has no key values.</summary>
    public static IReadOnlyDictionary<Requirement, IReadOnlyList<string>> WithoutKeyWords { get; } =
        new Dictionary<Requirement, IReadOnlyList<string>>
        {
            [Requirement.Control] = ["opens-derived-keys", "holds-derived-keys"]
        };

    /// <summary>Gets the capabilities a reader has only where its sites relate the values they reach.</summary>
    public static IReadOnlyDictionary<Requirement, IReadOnlyList<string>> WhereSitesRelate { get; } =
        new Dictionary<Requirement, IReadOnlyList<string>>
        {
            [Requirement.Masking] = ["holds-the-carried-keys"]
        };

    /// <summary>Determines whether a requirement's own writer or the entry receives a capability.</summary>
    public static bool HasCapability(Requirement requirement, string capability)
    {
        return (WriterMembers.TryGetValue(requirement, out var written) && written.ContainsKey(capability))
               || (AtEntry.TryGetValue(requirement, out var entered) && entered.Contains(capability));
    }

    public static bool IsWholeVariant(Requirement requirement, string capability)
    {
        return WholeVariants.TryGetValue(requirement, out var threaded) && threaded.Contains(capability);
    }

    public static bool IsUnkeyedBuild(Requirement requirement, string capability)
    {
        return WithoutKeyWords.TryGetValue(requirement, out var unkeyed) && unkeyed.Contains(capability);
    }

    public static bool IsRelatingBuild(Requirement requirement, string capability)
    {
        return WhereSitesRelate.TryGetValue(requirement, out var relating) && relating.Contains(capability);
    }
}
