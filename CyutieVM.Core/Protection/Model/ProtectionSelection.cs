namespace CyutieVM.Core.Protection.Model;

/// <summary>One protection that a build requests.</summary>
public sealed class ProtectionSelection
{
    /// <summary>Initializes a selection of one protection.</summary>
    /// <param name="name">The name of the protection in the registry.</param>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="name" /> is <c>null</c>.</exception>
    public ProtectionSelection(string name)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
    }

    /// <summary>Gets the protection's name.</summary>
    public string Name { get; }

    /// <summary>Gets the one stage of the protection this aims at. Null means the whole protection.</summary>
    public string? Stage { get; init; }

    /// <summary>Gets how many times this runs within one round.</summary>
    public int Times { get; init; } = 1;
}
