namespace CyutieVM.Core.Generate.Requirements;

/// <summary>Lists the faults of one build and the base of each.</summary>
internal sealed class FaultChains
{
    /// <summary>The name used by a receiver that accepts everything. No fault has this name.</summary>
    public const int Everything = -1;

    private static readonly string[] BaseThrown =
    [
        "System.DivideByZeroException",
        "System.ArithmeticException",
        "System.SystemException",
        "System.Exception",
        "System.OverflowException",
        "System.NullReferenceException",
        "System.IndexOutOfRangeException",
        "System.InvalidCastException",
        "System.OutOfMemoryException"
    ];

    private static readonly int[] BaseAbove =
        [1, 2, 3, Everything, 1, 2, 2, 2, 2];

    private readonly int[] _above;
    private readonly string?[] _thrown;

    private FaultChains(int[] above, string?[] thrown)
    {
        _above = above;
        _thrown = thrown;
    }

    /// <summary>Gets how many faults the engine itself raises. They are the first names of every build.</summary>
    public static int Raises => BaseThrown.Length;

    public static FaultChains Raised { get; } = new([.. BaseAbove], [.. BaseThrown]);

    public int Count => _above.Length;

    /// <summary>Gets the base every chain ends at. Objects of types outside these chains use it too.</summary>
    public int Root
    {
        get
        {
            for (var name = 0; name < _above.Length; name++)
                if (_above[name] == Everything)
                    return name;

            throw new InvalidOperationException(
                "These chains pass to each other but every chain of a build must end at one that passes to nothing.");
        }
    }

    public static FaultChains Over(IReadOnlyList<int> above)
    {
        return Over(above, new Dictionary<int, string>());
    }

    public static FaultChains Over(IReadOnlyList<int> above, IReadOnlyDictionary<int, string> named)
    {
        if (above.Count < BaseThrown.Length)
            throw new ArgumentException(
                $"These chains name {above.Count} faults but every build names first the {BaseThrown.Length} faults "
                + "the engine itself raises.", nameof(above));

        var thrown = new string?[above.Count];
        for (var name = 0; name < BaseThrown.Length; name++) thrown[name] = BaseThrown[name];

        foreach (var (name, spelling) in named)
        {
            if (name < BaseThrown.Length || name >= above.Count)
                throw new ArgumentException(
                    $"A host type is given for the fault named {name} but the names a build's own programs contribute "
                    + $"run from {BaseThrown.Length} to {above.Count - 1}.", nameof(named));

            thrown[name] = spelling;
        }

        return new FaultChains([.. above], thrown);
    }

    /// <summary>Returns the base of one fault. The result is <c>-1</c> at the root.</summary>
    public int Above(int name)
    {
        AssertName(name, "the fault whose base is read");

        return _above[name];
    }

    /// <summary>Returns one fault's whole chain, innermost first.</summary>
    public IReadOnlyList<int> Chain(int name)
    {
        AssertName(name, "the fault whose chain is read");

        List<int> chain = [];
        for (var at = name; at != Everything; at = _above[at]) chain.Add(at);

        return chain;
    }

    /// <summary>Returns the host's name for one fault. It is null for a type of the program.</summary>
    public string? Thrown(int name)
    {
        AssertName(name, "the fault whose host type is read");

        return _thrown[name];
    }

    public int? NameOf(string thrown)
    {
        for (var name = 0; name < _thrown.Length; name++)
            if (string.Equals(_thrown[name], thrown, StringComparison.Ordinal))
                return name;

        return null;
    }

    /// <summary>Adds one type's chain, listed innermost first.</summary>
    public FaultChains Naming(IReadOnlyList<string> chain)
    {
        if (chain.Count == 0)
            throw new ArgumentException("A chain names the fault it is the chain of.", nameof(chain));

        List<int> above = [.. _above];
        List<string?> thrown = [.. _thrown];
        var held = PositionOf(thrown, chain[^1])
                   ?? throw new ArgumentException(
                       $"A chain passes through '{chain[^1]}' but these chains have no name for it. A fault named "
                       + "under it would be a second base.", nameof(chain));

        for (var at = chain.Count - 2; at >= 0; at--)
        {
            if (PositionOf(thrown, chain[at]) is { } already)
            {
                held = already;

                continue;
            }

            thrown.Add(chain[at]);
            above.Add(held);
            held = thrown.Count - 1;
        }

        return new FaultChains([.. above], [.. thrown]);
    }

    /// <summary>Determines whether these chains contain every name of another table at the same position.</summary>
    public bool Extends(FaultChains held)
    {
        if (held.Count > Count) return false;

        for (var name = 0; name < held.Count; name++)
            if (_above[name] != held._above[name]
                || !string.Equals(_thrown[name], held._thrown[name], StringComparison.Ordinal))
                return false;

        return true;
    }

    /// <summary>Computes a preorder that makes every fault's descendants one contiguous run.</summary>
    public (int[] Index, int[] Extent) Preorder(WordStream words)
    {
        List<int>[] below = new List<int>[Count];
        for (var name = 0; name < Count; name++) below[name] = [];

        var root = Everything;
        for (var name = 0; name < Count; name++)
        {
            if (_above[name] == Everything) root = name;
            else below[_above[name]].Add(name);
        }

        if (root == Everything)
            throw new InvalidOperationException(
                "These chains have no fault that passes to nothing and the order has no start.");

        foreach (var children in below)
            for (var at = children.Count - 1; at > 0; at--)
            {
                var taken = (int)(words.Next() % (ulong)(at + 1));
                (children[at], children[taken]) = (children[taken], children[at]);
            }

        var index = new int[Count];
        var extent = new int[Count];
        Walk(below, root, index, extent, 0);

        return (index, extent);
    }

    public void AssertName(int name, string what)
    {
        if (name >= 0 && name < Count) return;

        throw new ArgumentOutOfRangeException(
            nameof(name), name,
            $"{what} names nothing because a fault is named by a position of the {Count} chains this build names.");
    }

    private static int? PositionOf(IReadOnlyList<string?> thrown, string named)
    {
        for (var at = 0; at < thrown.Count; at++)
            if (string.Equals(thrown[at], named, StringComparison.Ordinal))
                return at;

        return null;
    }

    private static int Walk(IReadOnlyList<List<int>> below, int name, int[] index, int[] extent, int next)
    {
        index[name] = next++;
        extent[name] = 1;
        foreach (var child in below[name])
        {
            next = Walk(below, child, index, extent, next);
            extent[name] += extent[child];
        }

        return next;
    }
}
