namespace CyutieVM.Core.Compile.Injection;

internal sealed record InjectedGuardReport
{
    /// <summary>Gets how many guards were removed. A condition and its throw count as one.</summary>
    public required int RemovedCount { get; init; }

    /// <summary>Gets each remaining raise as a method and an exception type.</summary>
    public required IReadOnlyList<string> RemainingRaises { get; init; }
}
