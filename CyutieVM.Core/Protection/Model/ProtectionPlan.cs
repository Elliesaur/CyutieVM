namespace CyutieVM.Core.Protection.Model;

/// <summary>What a build requests of its protections.</summary>
public sealed class ProtectionPlan
{
    /// <summary>Gets the plan that runs every protection once.</summary>
    public static ProtectionPlan Default { get; } = new();

    /// <summary>Gets the plan for compiles below the outermost level. It runs no protection.</summary>
    internal static ProtectionPlan Nothing { get; } = new() { RunsNothing = true };

    /// <summary>Gets the protections to run. An empty list runs every protection in the registry.</summary>
    public IReadOnlyList<ProtectionSelection> Protections { get; init; } = [];

    /// <summary>Gets the protections that do not run although the plan selects them.</summary>
    public IReadOnlyList<string> Without { get; init; } = [];

    /// <summary>
    ///     Gets whether this plan runs no protection at all. An empty list otherwise runs every protection.
    /// </summary>
    internal bool RunsNothing { get; init; }

    /// <summary>Gets how many times the selected set runs.</summary>
    public int Rounds { get; init; } = 1;

    /// <summary>Reads a plan from its written form.</summary>
    /// <param name="written">
    ///     Comma separated selections of the form <c>name/stage:count</c>. The stage and the count are optional. An
    ///     example is <c>diversification/mba diversifier:3</c>.
    /// </param>
    /// <param name="rounds">How many times the selected set runs.</param>
    /// <param name="without">Comma separated names of protections to leave out.</param>
    /// <returns>The plan. An empty text runs every protection once.</returns>
    /// <exception cref="ArgumentException">
    ///     Occurs when a selection names nothing or its count is not a number.
    /// </exception>
    public static ProtectionPlan Parse(string? written, int rounds, string? without = null)
    {
        List<ProtectionSelection> selections = [];
        foreach (var entry in (written ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var counted = entry.Split(':', 2);
            var aimed = counted[0].Split('/', 2);
            var name = aimed[0].Trim();
            if (name.Length == 0)
                throw new ArgumentException($"The selection '{entry.Trim()}' is not a protection.", nameof(written));

            var times = 1;
            if (counted.Length > 1 && !int.TryParse(counted[1].Trim(), out times))
                throw new ArgumentException(
                    $"The count '{counted[1].Trim()}' in the selection '{entry.Trim()}' is not a whole number of runs.",
                    nameof(written));

            selections.Add(new ProtectionSelection(name)
            {
                Stage = aimed.Length > 1 ? aimed[1].Trim() : null, Times = times
            });
        }

        return new ProtectionPlan
        {
            Protections = selections,
            Rounds = rounds,
            Without = (without ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        };
    }
}
