namespace CyutieVM.Core.Generate.Meaning;

/// <summary>Represents one operation of a program with no encoding chosen.</summary>
internal sealed class MeaningOp
{
    public required MeaningEffect Effect { get; init; }

    public IReadOnlyList<MeaningValue> Operands { get; init; } = [];

    public MeaningValue? Result { get; init; }

    /// <summary>Gets the position of the invoked program in the program list or <c>null</c> if none is named.</summary>
    public int? Callee { get; init; }

    /// <summary>
    ///     Gets which operand identifies the invoked program or <c>null</c> if the operation does itself.
    /// </summary>
    public int? EnteredBy { get; init; }

    public int InputCount => Effect is MeaningEffect.Invoke
        ? Operands.Count - (EnteredBy is null ? 0 : 1)
        : 0;

    public MeaningRelation? Relation { get; init; }

    /// <summary>
    ///     Gets the type the operation converts to or <c>null</c>. The result's type may differ because its location
    ///     can also contain values of other types.
    /// </summary>
    public MeaningType? ConvertsTo { get; init; }

    public bool ReadsSigned { get; init; }

    /// <summary>Gets the name of the callee of the host call or <c>null</c> if the operation makes none.</summary>
    public string? HostCall { get; init; }

    /// <summary>Gets which arguments of a host call are host-owned values or <c>null</c> if unspecified.</summary>
    public IReadOnlyList<bool>? HostObjectArguments { get; init; }

    /// <summary>Gets whether a host call returns a host-owned value or <c>null</c> if unspecified.</summary>
    public bool? ReturnsHostValue { get; init; }

    /// <summary>
    ///     Gets which arguments of a host call may refer to an engine location as well as a host-owned value.
    /// </summary>
    public IReadOnlyList<bool>? LocatableArguments { get; init; }

    /// <summary>
    ///     Gets whether a host call's result may refer to a location of the engine. The sign of the value tells which.
    /// </summary>
    public bool LocatableResult { get; init; }

    public MeaningControl Control { get; init; } = MeaningControl.None;

    public bool CanFault { get; init; }

    public int? EnclosingRegion { get; init; }

    /// <summary>
    ///     Gets the program that resuming the suspended activation enters or <c>null</c> if none is named.
    /// </summary>
    public int? Resumption { get; init; }

    /// <summary>Gets the program entered by the stand-in for this host call or <c>null</c> if there is none.</summary>
    public int? Enters { get; init; }

    /// <summary>
    ///     Gets the position of the receiver that takes this operation's fault or <c>null</c> if the fault escapes.
    /// </summary>
    public int? Handler { get; init; }

    /// <summary>Gets whether the operation belongs to the run of a filter. A filter raises no fault.</summary>
    public bool Filtering { get; init; }
}
