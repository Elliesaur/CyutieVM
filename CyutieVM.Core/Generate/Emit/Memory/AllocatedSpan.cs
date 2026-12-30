namespace CyutieVM.Core.Generate.Emit.Memory;

internal sealed class AllocatedSpan
{
    /// <summary>
    /// Gets the location holding how many positions past the run's first one the highest allocated part ends.
    /// </summary>
    public required string Above { get; init; }

    /// <summary>
    /// Gets the location holding how many positions before the run's end the lowest allocated part begins.
    /// </summary>
    public required string Below { get; init; }
}
