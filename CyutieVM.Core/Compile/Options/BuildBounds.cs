namespace CyutieVM.Core.Compile.Options;

internal static class BuildBounds
{
    /// <summary>The deepest level a build may reach by depth or by placement.</summary>
    public const int DeepestLevel = 2;

    /// <summary>The most shapes a variant may contain.</summary>
    public const int MostVariants = 64;

    /// <summary>The most blocks of a method a dispersal may copy.</summary>
    public const int MostDispersed = 64;

    /// <summary>The most of a hundred block edges that may be written as opaque predicates.</summary>
    public const int MostOpaqueEdges = 100;

    /// <summary>Describes the setting outside its range or returns <c>null</c> when none is.</summary>
    public static string? GetRangeError(CompileOptions options)
    {
        return Between("a variant", options.Variant, 0, MostVariants, "shapes (0 is the single runtime)")
               ?? Between(
                   "a dispersal", options.Dispersal, 0, MostDispersed, "blocks of a method (0 copies none)")
               ?? Between(
                   "an opaque edge share", options.OpaqueEdges, 0, MostOpaqueEdges,
                   "of a hundred block edges (0 writes none)")
               ?? AtLeast("a depth", options.Depth, 0)
               ?? AtLeast("a level's body count", options.LevelBodies, 1)
               ?? AtLeast("a count of fusion positions", options.FusionLimits.ReservedPositions, 0)
               ?? AtLeast("a count of learned patterns", options.FusionLimits.LearnedPatterns, 0)
               ?? AtLeast("a count of round trip passes", options.RoundTripPasses, 1)
               ?? AtLeast("an MBA budget", options.MbaBudget, 0)
               ?? AtLeast("a hashed equality budget", options.HashedEqualityBudget, 0)
               ?? AtLeast("a constant budget", options.ConstantEncodingBudget, 0)
               ?? (options.HardeningBudget < 1.0
                   ? $"a hardening budget is at least 1 but this build requests {options.HardeningBudget}."
                   : null);
    }

    private static string? Between(string knob, int value, int least, int most, string unit)
    {
        return value < least || value > most
            ? $"{knob} is between {least} and {most} {unit} but this build requests {value}."
            : null;
    }

    private static string? AtLeast(string knob, int value, int least)
    {
        return value < least ? $"{knob} is at least {least} but this build requests {value}." : null;
    }
}
