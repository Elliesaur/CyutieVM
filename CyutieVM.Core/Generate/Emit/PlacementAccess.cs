namespace CyutieVM.Core.Generate.Emit;

internal sealed class PlacementAccess
{
    public PlacementAccess(
        ApiMethod reads,
        ApiMethod writes,
        ApiMethod carries,
        ApiMethod held,
        ApiMethod points,
        ApiMethod keeps)
    {
        Reads = reads;
        Writes = writes;
        Transfers = carries;
        ReadMethod = held;
        Points = points;
        Stores = keeps;
    }

    public ApiMethod Reads { get; }

    public ApiMethod Writes { get; }

    /// <summary>Gets the Store form's write for a value the access returns without reading it.</summary>
    public ApiMethod Transfers { get; }

    /// <summary>
    /// Gets the Activation form's read of a value stored in the running record.
    /// </summary>
    public ApiMethod ReadMethod { get; }

    /// <summary>Gets the Activation form's address of a position the running record points into.</summary>
    public ApiMethod Points { get; }

    /// <summary>Gets the Activation form's write of a value into a slot of the running record.</summary>
    public ApiMethod Stores { get; }
}
