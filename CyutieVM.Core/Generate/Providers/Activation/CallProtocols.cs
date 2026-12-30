using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Activation;

/// <summary>Chooses and reads how an engine runs an invoked activation.</summary>
internal static class CallProtocols
{
    public const string Protocol = "call-protocol";

    /// <summary>The name by which an envelope forbids the tail protocol.</summary>
    public const string TailBar = TailName;

    public const int DeepestNested = 48;

    private const string TrampolinedName = "trampolined";
    private const string NestedName = "nested";
    private const string TailName = "tail";

    public static FormParameters AddProtocol(FormParameters parameters, WordStream words, FormDescription chosenSoFar)
    {
        var pick = words.Next();
        var open = Open(chosenSoFar);

        return parameters.WithChoice(Protocol, Named(open[(int)(pick % (ulong)open.Count)]));
    }

    public static CallProtocol Of(FormParameters parameters)
    {
        return parameters.Choices.TryGetValue(Protocol, out var name) ? Parsed(name) : CallProtocol.Trampolined;
    }

    public static string Named(CallProtocol protocol)
    {
        return protocol switch
        {
            CallProtocol.Trampolined => TrampolinedName,
            CallProtocol.Nested => NestedName,
            CallProtocol.Tail => TailName,
            _ => throw new ArgumentOutOfRangeException(nameof(protocol), protocol, "No such protocol exists.")
        };
    }

    /// <summary>
    /// Determines whether a build can run an invoked activation as a nested or tail call of the host.
    /// </summary>
    public static bool Nests(RequirementSet set)
    {
        var nesting = Math.Min(set.ActivationBound, set.Needed.Nested);

        return nesting > Activations.Alone
               && nesting <= DeepestNested
               && set.Needed.Receivers == 0
               && !set.Needs(Requirement.Isolation)
               && !set.Needs(Requirement.Suspension);
    }

    private static IReadOnlyList<CallProtocol> Open(FormDescription chosenSoFar)
    {
        if (!Nests(chosenSoFar.Set)) return [CallProtocol.Trampolined];

        var barred = chosenSoFar.Envelope?.BarredProtocols ?? [];
        List<CallProtocol> open = [];
        foreach (var protocol in Enum.GetValues<CallProtocol>())
            if (!barred.Contains(Named(protocol), StringComparer.Ordinal))
                open.Add(protocol);

        return open.Count == 0 ? [CallProtocol.Trampolined] : open;
    }

    private static CallProtocol Parsed(string name)
    {
        return name switch
        {
            TrampolinedName => CallProtocol.Trampolined,
            NestedName => CallProtocol.Nested,
            TailName => CallProtocol.Tail,
            _ => throw new FormatException($"No call protocol is called '{name}'.")
        };
    }
}
