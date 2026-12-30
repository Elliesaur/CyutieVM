namespace CyutieVM.Core.Front.Analysis;

/// <summary>The allocations of one kind that may reach a value.</summary>
internal sealed class Allocations<T>
    where T : class
{
    private readonly HashSet<T> _made;

    public Allocations(IEqualityComparer<T> comparer)
    {
        _made = new HashSet<T>(comparer);
    }

    /// <summary>Gets whether an untracked allocation may reach the value.</summary>
    public bool Any { get; private set; }

    public IReadOnlyCollection<T> Made => _made;

    /// <summary>Adds an allocation and returns whether it was new. Null means an untracked one.</summary>
    public bool Add(T? made)
    {
        if (made is not null) return _made.Add(made);
        if (Any) return false;

        Any = true;
        return true;
    }

    public bool AddAll(Allocations<T> other)
    {
        var added = other.Any && Add(null);
        foreach (var made in other._made) added |= _made.Add(made);

        return added;
    }
}
