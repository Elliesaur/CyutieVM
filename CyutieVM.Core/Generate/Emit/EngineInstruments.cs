namespace CyutieVM.Core.Generate.Emit;

/// <summary>Describes the instrumentation the environment requests for one build's emitted engine.</summary>
internal static class EngineInstruments
{
    /// <summary>The variable that names the program a build's entry enters.</summary>
    public const string EntryCall = "CYUTIEVM_ENGINE_DOOR";

    /// <summary>
    /// The variable that enables tracing in the drive. Its value caps the number of lines one artifact writes.
    /// </summary>
    public const string TraceVariable = "CYUTIEVM_ENGINE_TRACE";

    /// <summary>The variable that makes the listing name every read that no path reaching it writes.</summary>
    public const string UnwrittenVariable = "CYUTIEVM_ENGINE_UNWRITTEN";

    /// <summary>The variable that makes a build write the description its engine was chosen as.</summary>
    public const string DescriptionVariable = "CYUTIEVM_ENGINE_DESCRIPTION";

    /// <summary>The variable that makes a build write where the chosen Store form placed every value.</summary>
    public const string PlacementVariable = "CYUTIEVM_ENGINE_PLACEMENT";

    /// <summary>
    /// The variable that makes the arm an opaque edge predicate never takes raise an exception naming the predicate.
    /// </summary>
    public const string FalseEdgeVariable = "CYUTIEVM_ENGINE_FALSE_EDGE";

    /// <summary>The variable that makes a build write the shaping it ran. Its value names the file.</summary>
    public const string ShapingVariable = "CYUTIEVM_ENGINE_SHAPING";

    /// <summary>The variable that names the directory every level a build makes by re-input is written to.</summary>
    public const string LevelsVariable = "CYUTIEVM_LEVEL_WRITTEN";

    private const int Lines = 20000;

    /// <summary>Gets which program the entry enters. <c>null</c> means the one the host starts.</summary>
    public static int? EntryRun { get; } = ReadRequested();

    public static int TracedLines { get; } = Capped();

    public static bool Traces => TracedLines > 0;

    public static bool ReadsUnwritten { get; } =
        Environment.GetEnvironmentVariable(UnwrittenVariable) is { Length: > 0 };

    public static bool WritesDescription { get; } =
        Environment.GetEnvironmentVariable(DescriptionVariable) is { Length: > 0 };

    public static bool WritesPlacement { get; } =
        Environment.GetEnvironmentVariable(PlacementVariable) is { Length: > 0 };

    public static bool RaisesFalseEdge { get; } =
        Environment.GetEnvironmentVariable(FalseEdgeVariable) is { Length: > 0 };

    public static string? ShapingFile { get; } =
        Environment.GetEnvironmentVariable(ShapingVariable) is { Length: > 0 } requested ? requested : null;

    /// <summary>Gets the directory each level beneath the outermost is written to as a module.</summary>
    public static string? LevelsDirectory { get; } =
        Environment.GetEnvironmentVariable(LevelsVariable) is { Length: > 0 } requested ? requested : null;

    private static int? ReadRequested()
    {
        if (Environment.GetEnvironmentVariable(EntryCall) is not { Length: > 0 } requested) return null;

        return int.TryParse(requested, out var program) && program >= 0 ? program : null;
    }

    private static int Capped()
    {
        if (Environment.GetEnvironmentVariable(TraceVariable) is not { Length: > 0 } requested) return 0;

        return int.TryParse(requested, out var lines) && lines > 0 ? lines : Lines;
    }
}
