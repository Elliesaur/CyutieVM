using System.Globalization;
using System.Text;
using CyutieVM.Core.Compile.Options;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

// The text form of a description. A line is a path followed by its escaped values. A nested description is the same
// text under a longer path.
internal sealed partial class FormDescription
{
    private const string Version = "1";

    private const string Height = "engine";

    private const string Reference = "reference";

    private const string Number = "number";

    private const char HostObject = 'h';

    private const char Counted = 'w';

    private const string Nothing = "-";

    public string Serialize()
    {
        List<string> lines = [];
        Write(lines, string.Empty);

        return string.Join("\n", lines);
    }

    public static FormDescription Deserialize(string text)
    {
        List<string> lines = [];
        foreach (var line in text.Split('\n'))
        {
            var stated = line.TrimEnd('\r');
            if (stated.Length > 0) lines.Add(stated);
        }

        try
        {
            return Read(lines);
        }
        catch (Exception refused) when (refused is ArgumentException
                                           or InvalidOperationException
                                           or NotSupportedException
                                           or KeyNotFoundException
                                           or FormCompositionException)
        {
            throw new FormatException(refused.Message, refused);
        }
    }

    /// <summary>Writes a stack of descriptions as text with the outermost engine first.</summary>
    public static string SerializeEvery(IReadOnlyList<FormDescription> stack)
    {
        if (stack.Count == 0)
            throw new ArgumentException("A stack must contain at least one engine.", nameof(stack));

        List<string> lines = [];
        for (var at = 0; at < stack.Count; at++)
        {
            Put(lines, string.Empty, Height, Encoded(stack.Count - 1 - at));
            stack[at].Write(lines, string.Empty);
        }

        return string.Join("\n", lines);
    }

    /// <summary>Reads what <see cref="SerializeEvery" /> wrote with the outermost engine first.</summary>
    public static IReadOnlyList<FormDescription> DeserializeEvery(string text)
    {
        List<List<string>> engines = [];
        List<int> heights = [];
        foreach (var line in text.Split('\n'))
        {
            var stated = line.TrimEnd('\r');
            if (stated.Length == 0) continue;

            if (!stated.StartsWith(Height + " ", StringComparison.Ordinal))
            {
                if (engines.Count == 0) return [Deserialize(text)];

                engines[^1].Add(stated);

                continue;
            }

            var (path, values) = Parsed(stated);
            heights.Add(Whole(One(values, path), path));
            engines.Add([]);
        }

        if (engines.Count == 0) return [Deserialize(text)];

        try
        {
            for (var at = 0; at < heights.Count; at++)
                if (heights[at] != engines.Count - 1 - at)
                    throw new FormatException(
                        $"A stack of {engines.Count} engines is written outermost first. The engine here must declare "
                        + $"height {engines.Count - 1 - at} and declares {heights[at]}.");

            List<FormDescription> read = [];
            foreach (var engine in engines) read.Add(Read(engine));

            return read;
        }
        catch (Exception refused) when (refused is ArgumentException
                                           or InvalidOperationException
                                           or NotSupportedException
                                           or KeyNotFoundException
                                           or FormCompositionException)
        {
            throw new FormatException(refused.Message, refused);
        }
    }

    private static void WriteEnvelope(List<string> lines, string prefix, EngineEnvelope envelope)
    {
        Put(lines, prefix, "stated");

        if (envelope.Widest is { } widest) Put(lines, prefix, "widest", Encoded(widest));

        foreach (var withheld in envelope.Withheld.Order(StringComparer.Ordinal))
            Put(lines, prefix, "withheld", withheld);

        foreach (var barred in envelope.BarredHomes.Order(StringComparer.Ordinal))
            Put(lines, prefix, "barred-home", barred);

        foreach (var barred in envelope.BarredProtocols.Order(StringComparer.Ordinal))
            Put(lines, prefix, "barred-protocol", barred);
        foreach (var barred in envelope.BarredStorages.Order())
            Put(lines, prefix, "barred-storages", Encoded(barred));

        // Writing these only when set keeps other envelope texts unchanged.
        if (envelope.MixesProgramForms) Put(lines, prefix, "mixes-program-forms");
        if (envelope.AvoidsFlattening) Put(lines, prefix, "avoids-flattening");

        foreach (var requirement in Enum.GetValues<Requirement>())
        {
            if (!envelope.AllowedForms.TryGetValue(requirement, out var permitted)) continue;

            foreach (var form in permitted.Order(StringComparer.Ordinal))
                Put(lines, prefix, "permitted", requirement.ToString(), form);
        }

        if (envelope.FixedAt.Count > 0)
        {
            Put(lines, prefix, "engine", Encoded(envelope.Engine));
            foreach (var (engine, fixes) in envelope.FixedAt.OrderBy(one => one.Key))
                foreach (var requirement in Enum.GetValues<Requirement>())
                    if (fixes.TryGetValue(requirement, out var form))
                        Put(lines, prefix, "fixed-at", Encoded(engine), requirement.ToString(), form);
        }

        envelope.Supplied?.Write(lines, prefix + "supplied/");
    }

    private static void WriteForm(List<string> lines, string prefix, FormChoice chosen)
    {
        Put(lines, prefix, "name", chosen.Form);
        Put(lines, prefix, "per-slot", Encoded(chosen.EmitsPerSlot));

        foreach (var number in chosen.Parameters.Numbers.OrderBy(one => one.Key, StringComparer.Ordinal))
            Put(lines, prefix, "number", number.Key, Encoded(number.Value));

        foreach (var choice in chosen.Parameters.Choices.OrderBy(one => one.Key, StringComparer.Ordinal))
            Put(lines, prefix, "choice", choice.Key, choice.Value);

        foreach (var capability in chosen.Parameters.Capabilities.Order(StringComparer.Ordinal))
            Put(lines, prefix, "capability", capability);
    }

    private static void Put(List<string> lines, string prefix, string path, params string[] values)
    {
        var written = new StringBuilder(prefix);
        written.Append(path);
        foreach (var value in values)
        {
            written.Append(' ');
            written.Append(Escape(value));
        }

        lines.Add(written.ToString());
    }

    private static string Escape(string value)
    {
        var written = new StringBuilder(value.Length);
        foreach (var letter in value)
            switch (letter)
            {
                case '\\':
                    written.Append("\\\\");
                    break;
                case ' ':
                    written.Append("\\s");
                    break;
                case '\n':
                    written.Append("\\n");
                    break;
                case '\r':
                    written.Append("\\r");
                    break;
                default:
                    written.Append(letter);
                    break;
            }

        return written.ToString();
    }

    private static string Unescape(string value)
    {
        if (!value.Contains('\\')) return value;

        var read = new StringBuilder(value.Length);
        for (var at = 0; at < value.Length; at++)
        {
            if (value[at] != '\\')
            {
                read.Append(value[at]);

                continue;
            }

            if (++at == value.Length)
                throw new FormatException("A description ends a value with an escape that names nothing.");

            read.Append(value[at] switch
            {
                '\\' => '\\',
                's' => ' ',
                'n' => '\n',
                'r' => '\r',
                _ => throw new FormatException(
                    $"The escape '\\{value[at]}' in a description is not valid.")
            });
        }

        return read.ToString();
    }

    private static string Encoded(long value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }

    private static string Encoded(bool value)
    {
        return value ? "true" : "false";
    }

    private static FormDescription Read(IReadOnlyList<string> lines)
    {
        List<Requirement> members = [];
        List<int> chained = [];
        Dictionary<int, string> namedFaults = [];
        List<CrossedShape> crossed = [];
        Dictionary<string, int> hostCallRuns = [];
        List<string> envelope = [];
        Dictionary<Requirement, List<string>> forms = [];
        List<string> fastProgram = [];
        Dictionary<LifetimeClass, int> needed = [];
        var activationBound = 0;
        var levelsRequested = 0;
        var typesNamed = 0;
        var suspensionBound = 0;
        var hostCallCount = 0;
        var neededBlocks = 0;
        var neededOperations = 0;
        var neededStated = 0;
        var neededOperands = 0;
        var neededResumed = 0;
        var neededReceivers = 0;
        var neededInputs = 0;
        var neededOwed = 0;
        var neededInitialisers = 0;
        var neededGuarded = 0;
        var neededNested = 1;
        var neededLaid = 0L;
        var neededPointed = 0;
        var versioned = false;

        foreach (var line in lines)
        {
            if (Under(line, "envelope", out var bound))
            {
                envelope.Add(bound);

                continue;
            }

            if (Under(line, "fast-program", out var fast))
            {
                fastProgram.Add(fast);

                continue;
            }

            if (Under(line, "form", out var chosen))
            {
                var cut = chosen.IndexOf('/');
                if (cut <= 0)
                    throw new FormatException($"A description contains an unknown requirement '{line}'.");

                var requirement = Named<Requirement>(chosen[..cut]);
                if (!forms.TryGetValue(requirement, out var held)) forms[requirement] = held = [];
                held.Add(chosen[(cut + 1)..]);

                continue;
            }

            var (path, values) = Parsed(line);
            switch (path)
            {
                case "version":
                    var stated = One(values, path);
                    if (!string.Equals(stated, Version, StringComparison.Ordinal))
                        throw new FormatException(
                            $"A description has version '{stated}' and this compiler reads {Version}.");

                    versioned = true;
                    break;

                case "set/member":
                    members.Add(Named<Requirement>(One(values, path)));
                    break;

                case "set/activation-bound":
                    activationBound = Whole(One(values, path), path);
                    break;

                case "set/hostCall-count":
                    hostCallCount = Whole(One(values, path), path);
                    break;

                case "set/levels-asked":
                    levelsRequested = Whole(One(values, path), path);
                    break;

                case "set/need-blocks":
                    neededBlocks = Whole(One(values, path), path);
                    break;

                case "set/need-operations":
                    neededOperations = Whole(One(values, path), path);
                    break;

                case "set/need-stated":
                    neededStated = Whole(One(values, path), path);
                    break;

                case "set/need-operands":
                    neededOperands = Whole(One(values, path), path);
                    break;

                case "set/need-resumed":
                    neededResumed = Whole(One(values, path), path);
                    break;

                case "set/need-receivers":
                    neededReceivers = Whole(One(values, path), path);
                    break;

                case "set/need-inputs":
                    neededInputs = Whole(One(values, path), path);
                    break;

                case "set/need-owed":
                    neededOwed = Whole(One(values, path), path);
                    break;

                case "set/need-initialisers":
                    neededInitialisers = Whole(One(values, path), path);
                    break;

                case "set/types-named":
                    typesNamed = Whole(One(values, path), path);
                    break;

                case "set/suspension-bound":
                    suspensionBound = Whole(One(values, path), path);
                    break;

                case "set/need-guarded":
                    neededGuarded = Whole(One(values, path), path);
                    break;

                case "set/need-nested":
                    neededNested = Whole(One(values, path), path);
                    break;

                case "set/need-laid":
                    neededLaid = Wide(One(values, path), path);
                    break;

                case "set/need-pointed":
                    neededPointed = Whole(One(values, path), path);
                    break;

                case "set/need-locations":
                    var (classed, counted) = Two(values, path);
                    needed[Named<LifetimeClass>(classed)] = Whole(counted, path);
                    break;

                case "set/fault-above":
                    chained.Add(Whole(One(values, path), path));
                    break;

                case "set/fault-named":
                    var (atName, spelled) = Two(values, path);
                    namedFaults[Whole(atName, path)] = spelled;
                    break;

                case "set/hostCall":
                    crossed.Add(ReadHostCall(values, path));
                    break;

                case "set/hostCall-run":
                    var (hostCallNamed, runs) = Two(values, path);
                    hostCallRuns[hostCallNamed] = Whole(runs, path);
                    break;

                default:
                    throw new FormatException(
                        $"A description cannot hold the '{path}' it contains.");
            }
        }

        if (!versioned) throw new FormatException("A description has no version.");

        var read = Over(
            RequirementSet.Of(
                members, activationBound, hostCallCount,
                chained.Count > 0 ? FaultChains.Over(chained, namedFaults) : null,
                WithTheirRuns(crossed, hostCallRuns),
                ProgramNeeds.Of(
                    blocks: neededBlocks, operations: neededOperations, operands: neededOperands,
                    locations: needed, stated: neededStated, resumed: neededResumed,
                    receivers: neededReceivers, inputs: neededInputs, owed: neededOwed,
                    initialisers: neededInitialisers, guarded: neededGuarded, nested: neededNested,
                    laid: neededLaid, pointed: neededPointed),
                levelsRequested,
                typesNamed,
                suspensionBound),
            envelope.Count > 0 ? ReadEnvelope(envelope) : null);

        foreach (var requirement in Enum.GetValues<Requirement>())
            if (forms.TryGetValue(requirement, out var held))
                read = read.With(ReadForm(requirement, held));

        if (fastProgram.Count > 0) read = read.WithFastProgram(ReadForm(Requirement.Program, fastProgram));

        return read;
    }

    private static EngineEnvelope ReadEnvelope(IReadOnlyList<string> lines)
    {
        List<string> withheld = [];
        List<string> barred = [];
        List<string> barredProtocols = [];
        List<int> storages = [];
        List<string> supplied = [];
        Dictionary<Requirement, List<string>> permitted = [];
        Dictionary<int, Dictionary<Requirement, string>> fixedAt = [];
        var engine = 0;
        int? widest = null;
        var mixes = false;
        var avoids = false;

        foreach (var line in lines)
        {
            if (Under(line, "supplied", out var pinned))
            {
                supplied.Add(pinned);

                continue;
            }

            var (path, values) = Parsed(line);
            switch (path)
            {
                case "stated":
                    break;

                case "mixes-program-forms":
                    mixes = true;
                    break;

                case "avoids-flattening":
                    avoids = true;
                    break;

                case "widest":
                    widest = Whole(One(values, path), path);
                    break;

                case "withheld":
                    withheld.Add(One(values, path));
                    break;

                case "barred-home":
                    barred.Add(One(values, path));
                    break;

                case "barred-protocol":
                    barredProtocols.Add(One(values, path));
                    break;

                case "barred-storages":
                    storages.Add(Whole(One(values, path), path));
                    break;

                case "permitted":
                    var (named, form) = Two(values, path);
                    var requirement = Named<Requirement>(named);
                    if (!permitted.TryGetValue(requirement, out var forms)) permitted[requirement] = forms = [];
                    forms.Add(form);
                    break;

                case "engine":
                    engine = Whole(One(values, path), path);
                    break;

                case "fixed-at":
                    var (at, fixing, fixedForm) = Three(values, path);
                    var level = Whole(at, path);
                    if (!fixedAt.TryGetValue(level, out var fixes)) fixedAt[level] = fixes = [];
                    fixes[Named<Requirement>(fixing)] = fixedForm;
                    break;

                default:
                    throw new FormatException(
                        $"An envelope cannot hold the '{path}' it contains.");
            }
        }

        return new EngineEnvelope
        {
            Withheld = withheld,
            BarredHomes = barred,
            BarredProtocols = barredProtocols,
            BarredStorages = storages,
            Widest = widest,
            AllowedForms = permitted.ToDictionary(one => one.Key, one => (IReadOnlyList<string>)one.Value),
            FixedAt = fixedAt.ToDictionary(
                one => one.Key, one => (IReadOnlyDictionary<Requirement, string>)one.Value),
            Engine = engine,
            MixesProgramForms = mixes,
            AvoidsFlattening = avoids,
            Supplied = supplied.Count > 0 ? Read(supplied) : null
        };
    }

    private static FormChoice ReadForm(Requirement requirement, IReadOnlyList<string> lines)
    {
        var parameters = FormParameters.None;
        string? name = null;
        var perSlot = false;

        foreach (var line in lines)
        {
            var (path, values) = Parsed(line);
            switch (path)
            {
                case "name":
                    name = One(values, path);
                    break;

                case "per-slot":
                    perSlot = Stated(One(values, path), path);
                    break;

                case "number":
                    var (number, spelled) = Two(values, path);
                    parameters = parameters.WithNumber(number, Wide(spelled, path));
                    break;

                case "choice":
                    var (choice, chosen) = Two(values, path);
                    parameters = parameters.WithChoice(choice, chosen);
                    break;

                case "capability":
                    parameters = parameters.Publishing(One(values, path));
                    break;

                default:
                    throw new FormatException(
                        $"A form cannot hold the '{path}' it contains.");
            }
        }

        if (name is null)
            throw new FormatException($"A description has parameters for {requirement} but no form name.");

        return new FormChoice(requirement, name, parameters) { EmitsPerSlot = perSlot };
    }

    private static bool Under(string line, string prefix, out string inner)
    {
        if (!line.StartsWith(prefix + "/", StringComparison.Ordinal))
        {
            inner = string.Empty;

            return false;
        }

        inner = line[(prefix.Length + 1)..];

        return true;
    }

    private static (string Path, string[] Values) Parsed(string line)
    {
        var fields = line.Split(' ');
        var values = new string[fields.Length - 1];
        for (var at = 1; at < fields.Length; at++) values[at - 1] = Unescape(fields[at]);

        return (fields[0], values);
    }

    private static string One(string[] values, string path)
    {
        return values.Length == 1
            ? values[0]
            : throw new FormatException(
                $"A description has '{path}' with {values.Length} values and it takes one.");
    }

    private static string WriteCarries(IReadOnlyList<bool> carries)
    {
        if (carries.Count == 0) return Nothing;

        var written = new StringBuilder(carries.Count);
        foreach (var carried in carries) written.Append(carried ? HostObject : Counted);

        return written.ToString();
    }

    private static IReadOnlyList<CrossedShape> WithTheirRuns(
        IReadOnlyList<CrossedShape> crossed, IReadOnlyDictionary<string, int> runs)
    {
        if (runs.Count == 0) return crossed;

        List<CrossedShape> carried = [];
        foreach (var hostCall in crossed)
            carried.Add(
                runs.TryGetValue(hostCall.Named, out var run)
                    ? new CrossedShape(hostCall.Named, hostCall.ReturnsHostObject, hostCall.ReferenceArguments, run)
                    : hostCall);

        return carried;
    }

    private static CrossedShape ReadHostCall(string[] values, string path)
    {
        var (named, results, passed) = Three(values, path);
        List<bool> carries = [];
        if (!string.Equals(passed, Nothing, StringComparison.Ordinal))
            foreach (var letter in passed)
                carries.Add(
                    letter switch
                    {
                        HostObject => true,
                        Counted => false,
                        _ => throw new FormatException(
                            $"A description has '{path}' passing '{passed}'. A value of a host call is written "
                            + $"'{HostObject}' or '{Counted}'.")
                    });

        return results switch
        {
            Reference => new CrossedShape(named, true, carries),
            Number => new CrossedShape(named, false, carries),
            _ => throw new FormatException(
                $"A description has '{path}' returning '{results}'. A host call returns '{Reference}' or '{Number}'.")
        };
    }

    private static (string First, string Second, string Third) Three(string[] values, string path)
    {
        return values.Length == 3
            ? (values[0], values[1], values[2])
            : throw new FormatException(
                $"A description has '{path}' with {values.Length} values and it takes three.");
    }

    private static (string First, string Second) Two(string[] values, string path)
    {
        return values.Length == 2
            ? (values[0], values[1])
            : throw new FormatException(
                $"A description has '{path}' with {values.Length} values and it takes two.");
    }

    private static T Named<T>(string value) where T : struct, Enum
    {
        return Enum.TryParse<T>(value, out var named) && Enum.IsDefined(named)
            ? named
            : throw new FormatException($"The value '{value}' in a description is not a {typeof(T).Name}.");
    }

    private static int Whole(string value, string path)
    {
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var whole)
            ? whole
            : throw new FormatException($"The value '{value}' of '{path}' in a description is not a number.");
    }

    private static long Wide(string value, string path)
    {
        return long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var wide)
            ? wide
            : throw new FormatException($"The value '{value}' of '{path}' in a description is not a number.");
    }

    private static bool Stated(string value, string path)
    {
        return value switch
        {
            "true" => true,
            "false" => false,
            _ => throw new FormatException(
                $"The value '{value}' of '{path}' in a description is neither true nor false.")
        };
    }

    private void Write(List<string> lines, string prefix)
    {
        Put(lines, prefix, "version", Version);

        foreach (var requirement in Set.Members) Put(lines, prefix, "set/member", requirement.ToString());

        Put(lines, prefix, "set/activation-bound", Encoded(Set.ActivationBound));
        Put(lines, prefix, "set/hostCall-count", Encoded(Set.HostCallCount));
        Put(lines, prefix, "set/levels-asked", Encoded(Set.LevelsRequested));
        Put(lines, prefix, "set/types-named", Encoded(Set.TypesNamed));
        Put(lines, prefix, "set/suspension-bound", Encoded(Set.SuspensionBound));
        Put(lines, prefix, "set/need-blocks", Encoded(Set.Needed.Blocks));
        Put(lines, prefix, "set/need-operations", Encoded(Set.Needed.Operations));
        Put(lines, prefix, "set/need-stated", Encoded(Set.Needed.OperationCount));
        Put(lines, prefix, "set/need-operands", Encoded(Set.Needed.Operands));
        Put(lines, prefix, "set/need-resumed", Encoded(Set.Needed.Resumed));
        Put(lines, prefix, "set/need-receivers", Encoded(Set.Needed.Receivers));
        Put(lines, prefix, "set/need-inputs", Encoded(Set.Needed.Inputs));
        Put(lines, prefix, "set/need-owed", Encoded(Set.Needed.Pending));
        Put(lines, prefix, "set/need-initialisers", Encoded(Set.Needed.Initialisers));
        Put(lines, prefix, "set/need-guarded", Encoded(Set.Needed.Guarded));
        Put(lines, prefix, "set/need-nested", Encoded(Set.Needed.Nested));
        Put(lines, prefix, "set/need-laid", Encoded(Set.Needed.MemoryPositions));
        if (Set.Needed.AddressedPositions > 0) Put(lines, prefix, "set/need-pointed", Encoded(Set.Needed.AddressedPositions));

        foreach (var lifetime in Enum.GetValues<LifetimeClass>())
            Put(
                lines, prefix, "set/need-locations",
                lifetime.ToString(), Encoded(Set.Needed.Locations(lifetime)));

        for (var name = 0; name < Set.Faults.Count; name++)
            Put(lines, prefix, "set/fault-above", Encoded(Set.Faults.Above(name)));

        // Names below `FaultChains.Raises` come from a table that every build has.
        for (var name = FaultChains.Raises; name < Set.Faults.Count; name++)
            if (Set.Faults.Thrown(name) is { } thrown)
                Put(lines, prefix, "set/fault-named", Encoded(name), thrown);

        foreach (var hostCall in Set.Crossed)
        {
            Put(
                lines, prefix, "set/hostCall",
                hostCall.Named,
                hostCall.ReturnsHostObject ? Reference : Number,
                WriteCarries(hostCall.ReferenceArguments));

            if (hostCall.Run > 0)
                Put(lines, prefix, "set/hostCall-run", hostCall.Named, Encoded(hostCall.Run));
        }

        if (Envelope is { } envelope) WriteEnvelope(lines, prefix + "envelope/", envelope);

        foreach (var requirement in Enum.GetValues<Requirement>())
            if (_forms.TryGetValue(requirement, out var chosen))
                WriteForm(lines, $"{prefix}form/{requirement}/", chosen);

        if (FastProgram is { } fast) WriteForm(lines, $"{prefix}fast-program/", fast);
    }
}
