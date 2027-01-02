using CyutieVM.Core;
using CyutieVM.Core.Compile.Config;
using CyutieVM.Core.Compile.Options;
using CyutieVM.Core.Compile.ParserTricks;
using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.CommandLine;

internal static class BuildArgumentParser
{
    private static readonly Dictionary<string, Action<BuildArguments, ArgumentReader>> Flags =
        new(StringComparer.Ordinal)
        {
            ["-o"] = (build, reader) => build.OutputPath = reader.ReadText(),
            ["--config"] = (build, reader) => build.Config = EngineConfig.Read(reader.ReadText()),
            ["--emit-recipe"] = (build, reader) => build.RecipePath = reader.ReadText(),
            ["--types"] = (build, reader) => build.Types = reader.ReadList(),
            ["--methods"] = (build, reader) => build.Methods = reader.ReadList(),
            ["--why"] = (build, reader) => build.ExplainedMethods = reader.ReadList(),
            ["--explain-refusals"] = (build, _) => build.ExplainRefusals = true,

            ["--mark"] = (build, reader) => build.Mark = reader.ReadText(),
            ["--nonce"] = (build, reader) => build.Nonce = reader.ReadText(),
            ["--reproducible"] = (build, _) => build.UseDevelopmentKeys = true,
            ["--licence"] = (build, reader) => build.LicencePath = reader.ReadText(),
            ["--licence-password"] = (build, reader) => build.LicencePassword = reader.ReadText(),
            ["--authority"] = (build, reader) => build.AuthorityPath = reader.ReadText(),
            ["--revocations"] = (build, reader) => build.RevocationsPath = reader.ReadText(),

            ["--engine"] = Option((options, reader) =>
                options with { StoredEngine = reader.ReadChoice<EngineChoice>() }),
            ["--engine-forms"] = Option((options, reader) =>
                options with { Envelope = options.Envelope with { Supplied = ReadForms(reader.ReadText()) } }),
            ["--variant"] = Option((options, reader) => options with { Variant = reader.ReadNumber() }),
            ["--instrumentation"] = Option((options, reader) =>
                options with { Instrumentation = ReadResponse(reader) }),
            ["--compile-threads"] = Option((options, reader) => options with { CompileThreads = reader.ReadNumber(1) }),

            ["--depth"] = Option((options, reader) => options with { Depth = reader.ReadNumber() }),
            ["--deepen"] = (build, reader) => build.Placements = reader.ReadList(),
            ["--offload"] = Option((options, reader) => options with { OffloadedCalcs = reader.ReadList() }),
            ["--offload-level"] = Option((options, reader) => options with { OffloadLevel = reader.ReadNumber() }),

            ["--instruction-set"] = Option((options, reader) =>
                options with { InstructionSet = reader.ReadChoice<InstructionSetSource>() }),
            ["--program-held"] = Option((options, reader) =>
                options with { Storage = reader.ReadChoice<ProgramStorage>() }),
            ["--nesting"] = Option((options, reader) => options with { Nesting = reader.ReadChoice<NestingMode>() }),
            ["--withhold"] = Option((options, reader) =>
                options with { Envelope = options.Envelope with { Withheld = reader.ReadList() } }),
            ["--fusion-positions"] = Option((options, reader) =>
                options with { FusionLimits = options.FusionLimits with { LearnedPatterns = reader.ReadNumber(0) } }),
            ["--level-bodies"] = Option((options, reader) => options with { LevelBodies = reader.ReadNumber(1) }),
            ["--level-opcodes"] = Option((options, reader) =>
                options with { LevelOpcodes = reader.ReadChoice<LevelOpcodes>() }),
            ["--metamorphic"] = Option((options, _) => options with { Metamorphic = true }),
            ["--regions-in-the-clear"] = Option((options, _) => options with { StageRegions = false }),

            ["--protections"] = (build, reader) => build.Protections = reader.ReadText(),
            ["--without"] = (build, reader) => build.Without = reader.ReadText(),
            ["--rounds"] = (build, reader) => build.Rounds = reader.ReadNumber(),
            ["--no-harden"] = (build, _) => build.Harden = false,
            ["--foldable"] = Option((options, reader) => Fold(options, reader.ReadText())),
            ["--hardening-budget"] = Option((options, reader) =>
                options with { HardeningBudget = reader.ReadDecimal(1) }),
            ["--mba-budget"] = Option((options, reader) => options with { MbaBudget = reader.ReadNumber(0) }),
            ["--hashed-equality-budget"] = Option((options, reader) =>
                options with { HashedEqualityBudget = reader.ReadNumber(0) }),
            ["--constant-budget"] = Option((options, reader) =>
                options with { ConstantEncodingBudget = reader.ReadNumber(0) }),
            ["--disperse"] = Option((options, reader) => options with { Dispersal = reader.ReadNumber() }),
            ["--opaque-edges"] = Option((options, reader) => options with { OpaqueEdges = reader.ReadNumber() }),
            ["--round-trip-passes"] = Option((options, reader) =>
                options with { RoundTripPasses = reader.ReadNumber(1) }),
            ["--no-string-runs"] = Option((options, _) => options with { StringRuns = false }),
            ["--absorb"] = Option((options, reader) => options with { CopyLimit = reader.ReadNumber() }),

            ["--anti-debug"] = Option((options, reader) =>
                options with { AntiDebug = AntiDebugNames.Level(reader.ReadText()) }),
            ["--anti-debug-readers"] = Option((options, reader) =>
                options with { AntiDebugReaders = AntiDebugNames.Readers(reader.ReadText().Split(',')) }),
            ["--anti-debug-keyed"] = Option((options, reader) => options with { AntiDebugKeyed = reader.ReadText() }),
            ["--strict-binding"] = Option((options, reader) =>
                options with { StrictBinding = ReadSystem(reader) }),
            ["--aot"] = Option((options, _) => options with { NativeAot = true }),
            ["--no-compile-ahead"] = Option((options, _) => options with { CompilesAhead = false }),

            ["--parser-tricks"] = Option((options, reader) =>
                options with { ParserTricks = ParserTrickCatalog.Parse(reader.ReadText().Split(',')) }),

            ["--secret"] = Option((options, reader) => options with { Secret = reader.ReadText() }),
            ["--secret-guard"] = Option((options, reader) =>
                options with { SecretGuard = string.Join(',', (string?[])[options.SecretGuard, reader.ReadText()]) }),
            ["--secret-unlock"] = Option((options, reader) => options with { SecretUnlock = reader.ReadText() }),
            ["--secret-rounds"] = Option((options, reader) => options with { SecretRounds = reader.ReadNumber() }),

            // For working on the compiler.
            ["--dump-program"] = Option((options, reader) => options with { DumpProgramTo = reader.ReadText() }),
            ["--pin-routine"] = Option((options, reader) => options with { PinnedRoutine = reader.ReadText() }),
            ["--traceable-names"] = Option((options, _) => options with { NameStyle = InjectedNameStyle.Traceable }),
            ["--art"] = Option((options, _) => options with { NameStyle = InjectedNameStyle.Art }),
            ["--mislead"] = Option((options, _) => options with { NameStyle = InjectedNameStyle.Misleading })
        };

    public static BuildArguments Parse(string inputPath, ArgumentReader reader)
    {
        var build = new BuildArguments { InputPath = inputPath };
        List<string> given = [];
        while (reader.Read())
            if (Flags.TryGetValue(reader.Current, out var apply))
            {
                given.Add(reader.Current);
                Apply(apply, build, reader);
            }
            else
            {
                build.ReasonLimit = int.TryParse(reader.Current, out var limit)
                    ? limit
                    : throw ArgumentReader.Unrecognized(reader.Current);
            }

        RefuseConflicts(build);
        if (build.Config is { } config) MergeConfig(build, config, given);

        return build;
    }

    private static Action<BuildArguments, ArgumentReader> Option(
        Func<CompileOptions, ArgumentReader, CompileOptions> set)
    {
        return (build, reader) => build.Options = set(build.Options, reader);
    }

    private static void Apply(Action<BuildArguments, ArgumentReader> apply, BuildArguments build, ArgumentReader reader)
    {
        try
        {
            apply(build, reader);
        }
        catch (Exception refused) when (refused is NotSupportedException or IOException
                                            or UnauthorizedAccessException)
        {
            throw new CommandException(refused.Message);
        }
    }

    private static void RefuseConflicts(BuildArguments build)
    {
        if (build.Types is not null && build.Methods is not null)
            throw new CommandException("--types and --methods cannot be combined; use one of them.");

        if (build.OutputPath is not null) return;

        if (build.Types is not null || build.Methods is not null)
            throw new CommandException("--types and --methods apply only to an artifact; pass -o with it.");
        if (build.Options.Depth > 0)
            throw new CommandException("--depth applies only to an artifact; pass -o with it.");
        if (build.Options.Variant > 0)
            throw new CommandException("--variant applies only to an artifact; pass -o with it.");
    }

    // BuildOptions applies the rest of the file once the assembly has been read.
    private static void MergeConfig(BuildArguments build, EngineConfig config, IReadOnlyList<string> given)
    {
        foreach (var flag in given)
            if (ConfigOwnership.GetRefusalReason(flag, config.Path) is { } reason)
                throw new CommandException(reason);

        if (config.Types.Count > 0) build.Types = config.Types;
        if (config.Methods.Count > 0) build.Methods = config.Methods;
        if (config.Placements.Count > 0) build.Placements = config.Placements;
        build.Protections = config.Protections() ?? build.Protections;
        build.Without = config.Without() ?? build.Without;
        build.Rounds = config.Rounds ?? build.Rounds;
        if (config.TurnsHardeningOff()) build.Harden = false;
    }

    private static FormDescription ReadForms(string path)
    {
        IReadOnlyList<FormDescription> described;
        try
        {
            described = FormDescription.DeserializeEvery(File.ReadAllText(path));
        }
        catch (Exception unreadable) when (unreadable is IOException or FormatException or FormCompositionException)
        {
            throw new CommandException($"cannot read the engine description: {unreadable.Message}");
        }

        return described.Count == 1
            ? described[0]
            : throw new CommandException(
                $"{path} holds {described.Count} engine descriptions; --engine-forms takes one.");
    }

    private static InstrumentationResponse ReadResponse(ArgumentReader reader)
    {
        return reader.HasValue()
            ? reader.ReadChoice(InstrumentationResponse.Loud, InstrumentationResponse.Silent)
            : InstrumentationResponse.Loud;
    }

    private static BoundSystem ReadSystem(ArgumentReader reader)
    {
        return reader.HasValue() ? reader.ReadChoice(BoundSystem.Linux, BoundSystem.Windows) : BoundSystem.Linux;
    }

    private static CompileOptions Fold(CompileOptions options, string list)
    {
        FoldableForms forms;
        try
        {
            forms = FoldableForms.Parse(list);
        }
        catch (ArgumentException refused)
        {
            throw CommandException.FromArgument(refused);
        }

        return options with
        {
            IdentityPredicates = forms.IdentityPredicates,
            LinearRewrites = forms.LinearRewrites,
            ZeroTerms = forms.ZeroTerms,
            RespelledArms = forms.RespelledArms,
            LiteralPairs = forms.LiteralPairs,
            BodySplits = forms.BodySplits
        };
    }
}
