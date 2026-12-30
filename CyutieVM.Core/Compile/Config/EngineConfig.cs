using System.Globalization;
using CyutieVM.Core.Compile.Depth;
using Tomlyn;
using Tomlyn.Parsing;
using Tomlyn.Syntax;
using CyutieVM.Core.Compile.Options;
using CyutieVM.Core.Compile.ParserTricks;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Compile.Config;

/// <summary>Represents a config document that has been read and validated.</summary>
internal sealed class EngineConfig
{
    private const int KnownSchema = 1;

    private readonly ConfigDocument _document;

    private EngineConfig(ConfigDocument document, string path)
    {
        _document = document;
        Path = path;
    }

    public string Path { get; }

    public IReadOnlyList<string> Methods => _document.Selection?.Methods ?? [];

    public IReadOnlyList<string> Types => _document.Selection?.Types ?? [];

    /// <summary>Gets the placements in their command line form.</summary>
    public IReadOnlyList<string> Placements => _document.Depth?.Placements ?? [];

    /// <summary>Reads one document and rejects anything it does not recognise.</summary>
    public static EngineConfig Read(string path)
    {
        var text = File.ReadAllText(path);
        var options = new TomlSerializerOptions
        {
            SourceName = path,

            DuplicateKeyHandling = TomlDuplicateKeyHandling.Error
        };

        // The syntax is parsed first because the binder cannot report the line of an error or a secret written at the
        // root.
        var syntax = SyntaxParser.Parse(text, options, path);
        if (syntax.HasErrors)
            throw new NotSupportedException(
                $"{path} is not a config this build can read: "
                + string.Join("; ", syntax.Diagnostics.Select(one => one.Message)) + ".");

        RefuseRootSecret(syntax, path);

        if (!TomlSerializer.TryDeserialize<ConfigDocument>(text, out var document, options)
            || document is null)
            throw new NotSupportedException(
                $"{path} is not a config this build can read: a value in it is not the shape its key takes.");

        var config = new EngineConfig(document, path);
        config.Refuse();

        return config;
    }

    /// <summary>Returns these options with every setting from the document that needs no module.</summary>
    public CompileOptions Apply(CompileOptions options)
    {
        var engine = _document.Engine;
        var protections = _document.Protections;
        var hardening = protections?.Hardening;
        var depth = _document.Depth;
        var secret = _document.Secret;

        if (engine?.InstructionSet is { } set)
            options = options with { InstructionSet = SetSource(set) };
        if (engine?.Nesting is { } nesting)
            options = options with { Nesting = ParseNesting(nesting) };
        if (engine?.Variant is { } variant) options = options with { Variant = variant };
        if (_document.Selection?.AcceptReadable is { } readable)
            options = options with { AcceptedReadable = readable };
        if (engine?.Metamorphic is { } metamorphic) options = options with { Metamorphic = metamorphic };
        if (engine?.Names is { } names) options = options with { NameStyle = ParseNameStyle(names) };
        if (engine?.Instrumentation is { } response)
            options = options with { Instrumentation = ParseResponse(response) };
        if (engine?.LearnedPatterns is { } positions)
            options = options with { FusionLimits = options.FusionLimits with { LearnedPatterns = positions } };

        var envelope = options.Envelope;
        if (engine?.OpcodeSet?.Withheld is { } withheld) envelope = envelope with { Withheld = withheld };
        if (engine?.OpcodeSet?.Widest is { } widest) envelope = envelope with { Widest = widest };
        if (engine?.PermittedForms is not null) envelope = envelope with { AllowedForms = Permits(engine) };
        if (MixesForms(engine)) envelope = envelope with { MixesProgramForms = true };
        if (PrefersSpeed(engine)) envelope = envelope with { AvoidsFlattening = true };
        if (engine?.Levels is { Count: > 0 }) envelope = envelope with { FixedAt = Fixes(engine, envelope) };
        if (ReadPinnedForms(engine) is { Count: > 0 } stack) envelope = envelope with { Supplied = stack[0] };

        options = options with { Envelope = envelope };

        if (protections?.Disperse is { } disperse) options = options with { Dispersal = disperse };
        if (protections?.OpaqueEdges is { } edges) options = options with { OpaqueEdges = edges };
        if (protections?.RoundTripPasses is { } passes) options = options with { RoundTripPasses = passes };

        if (hardening?.Budget is { } budget) options = options with { HardeningBudget = budget };
        if (hardening?.Mba is { } mba) options = options with { MbaBudget = mba };
        if (hardening?.Constants is { } constants)
            options = options with { ConstantEncodingBudget = constants };
        if (hardening?.HashedEquality is { } hashed)
            options = options with { HashedEqualityBudget = hashed };

        if (depth?.Depth is { } level) options = options with { Depth = level };
        if (depth?.Offload is { } offload)
            options = options with { OffloadedCalcs = Split(offload) };
        if (depth?.OffloadLevel is { } offloadLevel)
            options = options with { OffloadLevel = offloadLevel };
        if (depth?.LevelBodies is { } bodies) options = options with { LevelBodies = bodies };
        if (depth?.LevelOpcodes is { } opcodes) options = options with { LevelOpcodes = Opcodes(opcodes) };
        if (depth?.Level is { Count: > 0 } stated) options = options with { LevelSettings = ResolveLevels(stated) };

        if (secret?.Guards is { } guards) options = options with { SecretGuard = guards };
        if (secret?.Unlocks is { } unlocks) options = options with { SecretUnlock = unlocks };
        if (secret?.Rounds is { } secretRounds) options = options with { SecretRounds = secretRounds };

        if (_document.Compile?.Threads is { } threads) options = options with { CompileThreads = threads };

        if (_document.AntiDebug?.Level is { } antiDebug) options = options with { AntiDebug = AntiDebugNames.Level(antiDebug) };
        if (_document.AntiDebug?.Readers is { } readers) options = options with { AntiDebugReaders = AntiDebugNames.Readers(readers) };
        if (_document.AntiDebug?.Keyed is { } keyed) options = options with { AntiDebugKeyed = keyed };

        if (_document.ParserTricks?.Use is { } tricks)
            options = options with { ParserTricks = ParserTrickCatalog.Parse(tricks) };

        return options;
    }

    public int? Rounds => _document.Protections?.Rounds;

    public string? Protections()
    {
        return _document.Protections?.Plan is { Count: > 0 } plan ? string.Join(",", plan) : null;
    }

    public string? Without()
    {
        return _document.Protections?.Without is { Count: > 0 } without ? string.Join(",", without) : null;
    }

    public bool TurnsHardeningOff()
    {
        return _document.Protections?.Hardening?.Enabled == false;
    }

    private bool PrefersSpeed(ConfigEngine? engine)
    {
        return Priority(engine) == "speed";
    }

    private bool MixesForms(ConfigEngine? engine)
    {
        return Priority(engine) == "balanced";
    }

    private string Priority(ConfigEngine? engine)
    {
        return engine?.Priority switch
        {
            null => "protection",
            "protection" or "balanced" or "speed" => engine.Priority,
            var other => throw new NotSupportedException(
                $"{Path} sets the engine's priority to '{other}'. The priority is 'protection', 'balanced' or 'speed'.")
        };
    }

    private IReadOnlyDictionary<Requirement, IReadOnlyList<string>> Permits(ConfigEngine? engine)
    {
        Dictionary<Requirement, IReadOnlyList<string>> permitted = new();
        if (engine?.PermittedForms is not { } named) return permitted;

        foreach (var (requirement, forms) in named)
        {
            if (!Enum.TryParse(requirement.Replace("-", string.Empty), true, out Requirement read))
                throw new NotSupportedException(
                    $"{Path} permits forms for '{requirement}' but no engine has that requirement.");

            if (forms is not { Count: > 0 })
                throw new NotSupportedException(
                    $"{Path} permits no form for {read} and no engine can be chosen inside it. Leave the requirement "
                    + "out to permit every form.");

            List<string> served = [];
            foreach (var provider in FormCatalog.Providers)
                if (provider.Requirement == read) served.Add(provider.Form);

            var listed = string.Join(", ", served.Select(form => $"'{form}'"));
            foreach (var form in forms)
                if (!served.Contains(form, StringComparer.Ordinal))
                    throw new NotSupportedException(
                        $"{Path} permits '{form}' for {read}. That is not a form of it. Its forms are {listed}.");

            if (forms.Distinct(StringComparer.Ordinal).Count() < FormComposer.FewestToChooseBetween)
                throw new NotSupportedException(
                    $"{Path} permits one form for {read} but a draw needs {FormComposer.FewestToChooseBetween} to "
                    + $"choose between. Its forms are {listed}. Pin a description to fix one engine.");

            permitted[read] = [.. forms];
        }

        return permitted;
    }

    private IReadOnlyDictionary<int, IReadOnlyDictionary<Requirement, string>> Fixes(
        ConfigEngine engine, EngineEnvelope envelope)
    {
        Dictionary<int, Dictionary<Requirement, string>> fixes = new();

        foreach (var (named, forms) in engine.Levels!)
        {
            if (!int.TryParse(named, out var at) || at < 0)
                throw new NotSupportedException(
                    $"{Path} fixes forms at engine '{named}'. An engine is a number from 0 and engine 0 runs the "
                    + "program.");

            fixes[at] = new Dictionary<Requirement, string>();
            foreach (var (requirement, form) in forms)
            {
                if (!Enum.TryParse(requirement.Replace("-", string.Empty), true, out Requirement read))
                    throw new NotSupportedException(
                        $"{Path} fixes '{requirement}' at engine {at}. No engine has that requirement.");

                List<string> served = [];
                foreach (var provider in FormCatalog.Providers)
                    if (provider.Requirement == read) served.Add(provider.Form);

                if (!served.Contains(form, StringComparer.Ordinal))
                    throw new NotSupportedException(
                        $"{Path} fixes {read} as '{form}' at engine {at}. That is not a form of it. Its forms are "
                        + $"{string.Join(", ", served.Select(one => $"'{one}'"))}.");

                if (envelope.AllowedForms.TryGetValue(read, out var permitted)
                    && !permitted.Contains(form, StringComparer.Ordinal))
                    throw new NotSupportedException(
                        $"{Path} fixes {read} as '{form}' at engine {at} but [engine.permitted-forms] does not permit "
                        + "it.");

                fixes[at][read] = form;
            }
        }

        return fixes.ToDictionary(
            pair => pair.Key, pair => (IReadOnlyDictionary<Requirement, string>)pair.Value);
    }

    private IReadOnlyList<FormDescription> ReadPinnedForms(ConfigEngine? engine)
    {
        if (engine?.Description is not { Length: > 0 } named) return [];

        var at = System.IO.Path.IsPathRooted(named)
            ? named
            : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Path) ?? string.Empty, named);

        if (!File.Exists(at))
            throw new NotSupportedException($"{Path} pins the description at {at} but that is not a file.");

        try
        {
            var pinned = FormDescription.DeserializeEvery(File.ReadAllText(at));

            return pinned.Count > 1
                ? throw new NotSupportedException(
                    $"{Path} pins {pinned.Count} descriptions at {at}. Only the engine that runs the program takes "
                    + "one.")
                : pinned;
        }
        catch (Exception refused) when (refused is FormCompositionException or FormatException)
        {
            throw new NotSupportedException(
                $"{Path} pins the description at {at} but this build cannot read it: {refused.Message}");
        }
    }

    private static IReadOnlyList<string> Split(string names)
    {
        return names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static InstructionSetSource SetSource(string named)
    {
        return named switch
        {
            "chosen" => InstructionSetSource.Chosen,
            "machine" => InstructionSetSource.Machine,
            _ => throw new NotSupportedException(
                $"'{named}' is not an instruction set source. It is 'chosen' or 'machine'.")
        };
    }

    private static IReadOnlyDictionary<int, LevelSettings> ResolveLevels(Dictionary<string, ConfigLevel> stated)
    {
        Dictionary<int, LevelSettings> settled = [];
        foreach (var (named, level) in stated)
        {
            if (!int.TryParse(named, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                throw new NotSupportedException(
                    $"'depth.level.{named}' is not a level. A level is a number, 0 for the outermost compile.");

            settled[number] = new LevelSettings
            {
                Protections = level.Protections is { Count: > 0 } plan ? string.Join(",", plan) : null,
                Variant = level.Variant,
                Dispersal = level.Disperse,
                OpaqueEdges = level.OpaqueEdges,
                RoundTripPasses = level.RoundTripPasses,
                HardeningBudget = level.HardeningBudget,
                Metamorphic = level.Metamorphic,
                CryptoNative = level.Crypto switch
                {
                    null => null,
                    "native" => true,
                    "virtualized" => false,
                    _ => throw new NotSupportedException(
                        $"'{level.Crypto}' is not how a level keeps its algorithms. It is 'native' or 'virtualized'.")
                }
            };
        }

        return settled;
    }

    private static NestingMode ParseNesting(string named)
    {
        return named switch
        {
            "forwarded" => NestingMode.Forwarded,
            "true" => NestingMode.True,
            _ => throw new NotSupportedException(
                $"'{named}' is not a nesting mode. It is 'forwarded' or 'true'.")
        };
    }

    private static InjectedNameStyle ParseNameStyle(string named)
    {
        return named switch
        {
            "chosen" => InjectedNameStyle.Chosen,
            "traceable" => InjectedNameStyle.Traceable,
            "art" => InjectedNameStyle.Art,
            "misleading" => InjectedNameStyle.Misleading,
            _ => throw new NotSupportedException(
                $"'{named}' is not a naming style. It is 'chosen', 'traceable', 'art' or 'misleading'.")
        };
    }

    private static LevelOpcodes Opcodes(string named)
    {
        return named switch
        {
            "encoded" => LevelOpcodes.Encoded,
            "canonical" => LevelOpcodes.Canonical,
            _ => throw new NotSupportedException(
                $"'{named}' is not a level opcode choice. It is 'encoded' or 'canonical'.")
        };
    }

    private static InstrumentationResponse ParseResponse(string named)
    {
        return named switch
        {
            "ignored" => InstrumentationResponse.Ignored,
            "loud" => InstrumentationResponse.Loud,
            "silent" => InstrumentationResponse.Silent,
            _ => throw new NotSupportedException(
                $"'{named}' is not an instrumentation response. It is 'ignored', 'loud' or 'silent'.")
        };
    }

    private static void RefuseRootSecret(DocumentSyntax syntax, string path)
    {
        foreach (var pair in syntax.KeyValues)
            if (pair.Key?.ToString()?.Trim() is "secret" or "password" or "unlock")
                throw new NotSupportedException(
                    $"{path} contains a secret at its root. Pass the secret on the command line. Only the method it "
                    + "guards and the method that unlocks it belong in [secret].");
    }

    private void Refuse()
    {
        if (_document.Schema != KnownSchema)
            throw new NotSupportedException(
                $"{Path} declares schema {_document.Schema} and this build reads schema {KnownSchema}.");

        Unknown("", _document.Unknown);
        Unknown("engine", _document.Engine?.Unknown);
        Unknown("engine.opcode-set", _document.Engine?.OpcodeSet?.Unknown);
        Unknown("protections", _document.Protections?.Unknown);
        Unknown("protections.hardening", _document.Protections?.Hardening?.Unknown);
        Unknown("depth", _document.Depth?.Unknown);
        Unknown("selection", _document.Selection?.Unknown);
        Unknown("secret", _document.Secret?.Unknown);
        Unknown("compile", _document.Compile?.Unknown);
        Unknown("anti-debug", _document.AntiDebug?.Unknown);
        Unknown("parser-tricks", _document.ParserTricks?.Unknown);

        if (_document.Compile?.Threads is < 1)
            throw new NotSupportedException(
                $"{Path} sets {_document.Compile.Threads} threads in [compile]. A pass compiles on one or more.");

        if (_document.Selection is { Methods.Count: > 0, Types.Count: > 0 })
            throw new NotSupportedException(
                $"{Path} lists both methods and types in [selection]. A build takes one or the other.");
    }

    private void Unknown(string table, Dictionary<string, object>? unknown)
    {
        if (unknown is not { Count: > 0 }) return;

        var where = table.Length == 0 ? "at its root" : $"in [{table}]";
        foreach (var key in unknown.Keys)
            if (key is "secret" or "unlock" or "secret-unlock" or "password")
                throw new NotSupportedException(
                    $"{Path} contains '{key}' {where}. Pass the secret on the command line. Only the method it guards "
                    + "and the method that unlocks it belong in [secret].");

        throw new NotSupportedException(
            $"{Path} contains keys this build does not know {where}: '{string.Join("', '", unknown.Keys)}'.");
    }
}
