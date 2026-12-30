namespace CyutieVM.Core.Generate.Executed;

/// <summary>
/// Describes the values a kind's steps pass inside the handler and the record fields that leaves out.
/// </summary>
internal sealed class ExecutedFlow
{
    private readonly int[] _place;

    public ExecutedFlow(
        IReadOnlyDictionary<(int Step, int Value), int> forwards,
        IReadOnlySet<int> skipped,
        IReadOnlySet<int> left,
        int logical)
    {
        Forwards = forwards;
        Skipped = skipped;

        _place = new int[logical];
        var kept = 0;
        for (var field = 0; field < logical; field++) _place[field] = left.Contains(field) ? -1 : kept++;

        Words = kept;
        Tag = Forwards.Count == 0 && Skipped.Count == 0
            ? string.Empty
            : "|flow"
              + string.Concat(Forwards.OrderBy(pair => pair.Key.Step).ThenBy(pair => pair.Key.Value)
                  .Select(pair => $";{pair.Key.Step}.{pair.Key.Value}<{pair.Value}"))
              + string.Concat(Skipped.Order().Select(step => $";x{step}"));
    }

    /// <summary>
    /// Maps each read of an earlier step's value to that step. The key is the reading step and value.
    /// </summary>
    public IReadOnlyDictionary<(int Step, int Value), int> Forwards { get; }

    /// <summary>Gets the steps whose results are not stored.</summary>
    public IReadOnlySet<int> Skipped { get; }

    /// <summary>Gets the number of values in a record of the kind.</summary>
    public int Words { get; }

    /// <summary>Gets the number of fields the steps address before any is left out.</summary>
    public int Logical => _place.Length;

    /// <summary>Gets the tag that distinguishes this flow from every other in a kind's key.</summary>
    public string Tag { get; }

    public bool Forwarding => Forwards.Count > 0;

    /// <summary>Returns where in the record a field is kept. A negative number means it is left out.</summary>
    public int Place(int field)
    {
        return _place[field];
    }
}
