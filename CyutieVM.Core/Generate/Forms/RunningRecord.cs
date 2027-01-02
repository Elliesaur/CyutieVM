using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>
///     Describes where an Activation form stores its records and how the live ones are located and sized.
/// </summary>
internal sealed class RunningRecord
{
    public required LifetimeClass Lifetime { get; init; }

    /// <summary>Gets the first position of the class where the records may be.</summary>
    public required long From { get; init; }

    /// <summary>Gets the first position after every record.</summary>
    public required long To { get; init; }

    /// <summary>
    ///     Gets the position of the running record's value in the store's class or <see langword="null" /> if the store
    ///     does not keep it.
    /// </summary>
    public long? RecordAt { get; init; }

    /// <summary>
    ///     Gets the name of the form's own location for the running record's value or <see langword="null" /> if there
    ///     is none.
    /// </summary>
    public string? RecordIn { get; init; }

    /// <summary>Gets the offset added to the running record's value to give the position it begins at.</summary>
    public required long Origin { get; init; }

    /// <summary>Gets the offset into a record of the field that contains its width.</summary>
    public required long WidthAt { get; init; }

    /// <summary>Gets how many positions at the start of a record contain the form's own fields.</summary>
    public required long Fields { get; init; }

    /// <summary>Gets the offset into a record of the field that refers to the record that entered it.</summary>
    public required long LinkAt { get; init; }

    /// <summary>
    ///     Gets the name of the routine that returns the record that entered a given one. <c>null</c> means the field
    ///     at <see cref="LinkAt" /> refers to it.
    /// </summary>
    public string? CallerIn { get; init; }

    /// <summary>
    ///     Gets the position in the store's class of the number of running activations or <see langword="null" /> if
    ///     the store does not keep it.
    /// </summary>
    public long? DepthAt { get; init; }

    /// <summary>
    ///     Gets the name of the form's own location for the number of running activations or <see langword="null" />.
    /// </summary>
    public string? DepthIn { get; init; }

    /// <summary>
    ///     Gets the start of the run in the dynamic class that activations point into or <see langword="null" /> if the
    ///     form allocates none.
    /// </summary>
    public long? AddressableFrom { get; init; }

    /// <summary>
    ///     Gets the offset of the record field containing the end of its pointed positions. That end is counted from
    ///     the run's origin.
    /// </summary>
    public long? AddressableEndAt { get; init; }
}
