namespace CyutieVM.Core.Generate.Emit.Host;

/// <summary>Describes the host calls of one emission and why some far sides were not written.</summary>
internal sealed class CrossedHostCallees
{
    private readonly Dictionary<string, int> _refused;

    public CrossedHostCallees(int entries, int declared, int returned, IReadOnlyDictionary<string, int> refused)
    {
        Entries = entries;
        Declared = declared;
        ReachedCount = returned;
        _refused = new Dictionary<string, int>(refused, StringComparer.Ordinal);
    }

    public static CrossedHostCallees None { get; } =
        new(0, 0, 0, new Dictionary<string, int>(StringComparer.Ordinal));

    /// <summary>Gets the number of entries the chosen Boundary form declares.</summary>
    public int Entries { get; }

    /// <summary>
    /// Gets the number of host calls in this build's engine including both the host's services and its own.
    /// </summary>
    public int Declared { get; }

    /// <summary>Gets the number of far sides that reach what their host call names.</summary>
    public int ReachedCount { get; }

    /// <summary>Gets the number of refused host calls for each reason.</summary>
    public IReadOnlyDictionary<string, int> Refused => _refused;
}
