using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.ExtentAndLifetime;

/// <summary>Chooses and reads where an engine keeps its state.</summary>
internal static class StateHomes
{
    public const string Home = "state-home";

    /// <summary>
    /// The parameter containing the value from which the field order of the object and a split are chosen.
    /// </summary>
    public const string Order = "state-order";

    private const string StaticsName = "statics";
    private const string ObjectName = "object";
    private const string SplitName = "split";

    public static FormParameters AddHome(FormParameters parameters, WordStream words, FormDescription chosenSoFar)
    {
        var order = words.Next();
        var pick = words.Next();
        var open = Open(chosenSoFar);

        return parameters
            .WithChoice(Home, Named(open[(int)(pick % (ulong)open.Count)]))
            .WithNumber(Order, (long)(order >> 1));
    }

    public static StateHome Of(FormParameters parameters)
    {
        return parameters.Choices.TryGetValue(Home, out var name) ? Parsed(name) : StateHome.Statics;
    }

    public static ulong OrderOf(FormParameters parameters)
    {
        return parameters.Numbers.TryGetValue(Order, out var order) ? (ulong)order : 0;
    }

    public static string Named(StateHome home)
    {
        return home switch
        {
            StateHome.Statics => StaticsName,
            StateHome.Object => ObjectName,
            StateHome.Split => SplitName,
            _ => throw new ArgumentOutOfRangeException(nameof(home), home, "No such home exists.")
        };
    }

    private static IReadOnlyList<StateHome> Open(FormDescription chosenSoFar)
    {
        if (chosenSoFar.Set.Needs(Requirement.Isolation) || chosenSoFar.Set.Needs(Requirement.Suspension))
            return [StateHome.Statics];

        var barred = chosenSoFar.Envelope?.BarredHomes ?? [];
        List<StateHome> open = [];
        foreach (var home in Enum.GetValues<StateHome>())
            if (!barred.Contains(Named(home), StringComparer.Ordinal))
                open.Add(home);

        return open.Count == 0 ? [StateHome.Statics] : open;
    }

    private static StateHome Parsed(string name)
    {
        return name switch
        {
            StaticsName => StateHome.Statics,
            ObjectName => StateHome.Object,
            SplitName => StateHome.Split,
            _ => throw new FormatException($"No state home is called '{name}'.")
        };
    }
}
