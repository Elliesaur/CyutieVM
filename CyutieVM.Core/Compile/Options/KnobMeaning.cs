using CyutieVM.Core.Generate.Executed;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Program;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Select.Sets;

namespace CyutieVM.Core.Compile.Options;

/// <summary>
///     Maps the knobs of the written runtime onto the generated engine and reports those with no effect.
/// </summary>
internal static class KnobMeaning
{
    public const string PatternsLearned = "learned patterns: ";

    /// <summary>Returns the envelope of a generated engine with the instruction set knobs applied.</summary>
    public static EngineEnvelope Apply(CompileOptions options)
    {
        var envelope = options.Envelope;
        if (!RequestsSet(options) || envelope.Supplied is not null) return envelope;
        if (envelope.FixedForm(Requirement.Program) is not null) return envelope;

        if (envelope.GetNotPermittedReason(Requirement.Program, PackedBytesProvider.Name) is { } barred)
            throw new NotSupportedException(
                $"This build requests an instruction set that only the Program form '{PackedBytesProvider.Name}' runs "
                + $"but {barred}.");

        Dictionary<int, IReadOnlyDictionary<Requirement, string>> fixes = new(envelope.FixedAt);
        Dictionary<Requirement, string> own = fixes.TryGetValue(envelope.Engine, out var held)
            ? new Dictionary<Requirement, string>(held)
            : new Dictionary<Requirement, string>();

        own[Requirement.Program] = PackedBytesProvider.Name;
        fixes[envelope.Engine] = own;

        return envelope with { FixedAt = fixes };
    }

    /// <summary>Determines whether a build requests that its programs be stored as records.</summary>
    public static bool Executes(CompileOptions options)
    {
        return options.ProgramsAsRecords ?? RequestsRecords(options);
    }

    /// <summary>Determines whether a build's knobs request records at any level they reach.</summary>
    public static bool RequestsRecords(CompileOptions options)
    {
        return options.InstructionSet == InstructionSetSource.Chosen || RequestsSet(options);
    }

    public static ExecutedKnobs Execution(CompileOptions options)
    {
        HashSet<MeaningEffect> withheld = [];
        foreach (var name in options.Envelope.Withheld)
            if (Enum.TryParse<MeaningEffect>(name, true, out var effect) && Enum.IsDefined(effect))
                withheld.Add(effect);

        return new ExecutedKnobs
        {
            Withheld = withheld,
            Widest = options.Envelope.Widest,
            Bodies = Math.Max(1, options.LevelBodies),
            Patterns = Math.Max(0, options.FusionLimits.LearnedPatterns),
            LongestPattern = Math.Max(2, options.FusionLimits.MostOperationsLearned),
            Canonical = options.LevelOpcodes == LevelOpcodes.Canonical,
            Rotates = options.Metamorphic
        };
    }

    /// <summary>
    ///     Describes what each knob that is not at its default does to the generated engine.
    /// </summary>
    public static IReadOnlyList<string> Statements(CompileOptions options)
    {
        if (!TargetEngine.ReportsKnobs(options)) return [];

        List<string> stated = [];
        var envelope = options.Envelope;
        var program = envelope.FixedForm(Requirement.Program);
        var executes = Executes(options) || options.InnermostHoldsRecords;
        if (options.InstructionSet == InstructionSetSource.Chosen && executes)
            stated.Add(
                "instruction-set chosen: every program a handler is written for is stored as records. Each record "
                + "names its kind by a value chosen for the build and is run by the handler of that kind");

        if (envelope.Withheld.Count > 0)
            stated.Add(
                program is null || program == PackedBytesProvider.Name
                    ? $"opcode-set withheld {string.Join(", ", envelope.Withheld)}: no handler is written for a "
                      + "withheld effect and a program using one is not stored as records. The Program form "
                      + $"'{PackedBytesProvider.Name}' numbers a withheld kind past every kind the build contains and "
                      + "refuses a program using one. A name that is not an operation has no effect"
                    : $"opcode-set withheld {string.Join(", ", envelope.Withheld)}: no handler is written for a "
                      + "withheld effect and a program using one is not stored as records. The configuration fixes the "
                      + $"Program form '{program}'. That form recovers no operation from material and writes such a "
                      + "program unchanged");

        if (envelope.Widest is { } widest)
            stated.Add(
                $"opcode-set widest {widest}: the build numbers at most {widest} kinds counting each body and each "
                + "learned pattern. A program whose kinds would pass that is written by the Program form instead");

        if (options.FusionLimits.LearnedPatterns != FusionLimits.Default.LearnedPatterns)
            stated.Add(
                executes
                    ? $"fusion-positions {options.FusionLimits.LearnedPatterns}: at most "
                      + $"{options.FusionLimits.LearnedPatterns} patterns are learned from the executed programs. Each "
                      + $"is a kind running up to {options.FusionLimits.MostOperationsLearned} operations one after "
                      + "the other and is merged pair by pair where the build contains the pair at least twice"
                    : $"fusion-positions {options.FusionLimits.LearnedPatterns}: no program is stored as records and "
                      + "no position is reserved for a kind of two operations");

        if (options.Foldable.Any)
            stated.Add(
                $"foldable {string.Join(", ", options.Foldable.On())}: each costs run time and a simplifier that needs "
                + "no key word removes it. No form is written unless it is named");

        if (options.Metamorphic)
            stated.Add(
                executes || options.Secret is not null
                    ? "metamorphic: an executed record stores a turn and its handler writes the record back under the "
                      + "next turn each time it runs. Isolated entries are the exception because one entry would read "
                      + "a record another is writing back"
                    : "metamorphic: no program is stored as records and nothing is written back as it runs");

        if (options.LevelOpcodes != LevelOpcodes.Encoded)
            stated.Add(
                executes || options.Secret is not null
                    ? $"level-opcodes {options.LevelOpcodes.ToString().ToLowerInvariant()}: the executed kinds are "
                      + "numbered in the order they are met with no draw"
                    : $"level-opcodes {options.LevelOpcodes.ToString().ToLowerInvariant()}: no program is stored as "
                      + "records and no kind is numbered. The flag changes nothing it ships");

        if (options.LevelBodies != 1)
            stated.Add(
                executes || options.Secret is not null
                    ? $"level-bodies {options.LevelBodies}: each executed kind has {options.LevelBodies} handlers and "
                      + "each record names one of them. Each handler reads the record's fields in an order chosen for "
                      + "it"
                    : $"level-bodies {options.LevelBodies}: no program is stored as records and no kind has a handler. "
                      + "The count changes nothing it ships");

        if (options.Nesting != NestingMode.Forwarded)
            stated.Add(
                $"nesting {options.Nesting.ToString().ToLowerInvariant()}: a level is the finished artifact protected "
                + "again and no host writes less than the level beneath it. The flag changes nothing it ships");

        return stated;
    }

    private static bool RequestsSet(CompileOptions options)
    {
        return options.Envelope.Withheld.Count > 0
               || options.Envelope.Widest is not null;
    }
}
