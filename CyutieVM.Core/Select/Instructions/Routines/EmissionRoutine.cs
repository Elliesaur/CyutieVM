namespace CyutieVM.Core.Select.Instructions.Routines;

internal sealed class EmissionRoutine<TWrite>
    where TWrite : Delegate
{
    /// <summary>Gets the name a build uses to pin this routine.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the most scratch registers this routine uses at once.</summary>
    public required int Scratch { get; init; }

    public required TWrite Write { get; init; }
}
