
namespace CyutieVM.Core.Select.Instructions.Routines;

/// <summary>Picks one of the routines that can emit a node kind.</summary>
internal sealed class RoutineSet<TWrite>
    where TWrite : Delegate
{
    private readonly IReadOnlyList<EmissionRoutine<TWrite>> _routines;

    public RoutineSet(IReadOnlyList<EmissionRoutine<TWrite>> routines)
    {
        if (routines.Count == 0)
            throw new ArgumentException(
                "An empty routine set is refused because a node kind with no routine cannot be emitted.",
                nameof(routines));

        _routines = routines;
    }

    /// <summary>Gets the routine names in the order that a site key indexes them.</summary>
    public IEnumerable<string> Names => _routines.Select(one => one.Name);

    public bool Contains(string name)
    {
        return _routines.Any(one => string.Equals(one.Name, name, StringComparison.Ordinal));
    }

    public EmissionRoutine<TWrite> Pick(ulong siteKey, string? pinned, int headroom)
    {
        if (pinned is not null)
            foreach (var one in _routines)
                if (string.Equals(one.Name, pinned, StringComparison.Ordinal))
                    return one;

        var fitting = _routines.Where(one => one.Scratch <= headroom).ToList();
        var chosen = fitting.Count > 0 ? fitting : _routines;

        return chosen[(int)(siteKey % (ulong)chosen.Count)];
    }
}
