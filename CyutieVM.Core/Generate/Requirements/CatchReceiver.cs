using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Requirements;

internal sealed class CatchReceiver
{
    public CatchReceiver(
        MeaningOp receiver,
        long named,
        long at,
        CatchReceiver? enclosing,
        long? owes = null,
        long? filter = null,
        long program = 0)
    {
        Receiver = receiver;
        Named = named;
        At = at;
        Enclosing = enclosing;
        PendingRun = owes;
        Filter = filter;
        Program = program;
    }

    /// <summary>Gets the operation that accepts the fault. Its operands name what is accepted.</summary>
    public MeaningOp Receiver { get; }

    /// <summary>Gets the value this build uses for this receiver. It is below the number of receivers.</summary>
    public long Named { get; }

    /// <summary>Gets the position where control goes when this receiver takes a fault.</summary>
    public long At { get; }

    public CatchReceiver? Enclosing { get; }

    /// <summary>Gets the position where the run this region is waiting for begins.</summary>
    public long? PendingRun { get; }

    /// <summary>Gets where this receiver's filter begins. Null means it has none.</summary>
    public long? Filter { get; }

    /// <summary>Gets the Program form's name for the program that contains this receiver.</summary>
    public long Program { get; }
}
