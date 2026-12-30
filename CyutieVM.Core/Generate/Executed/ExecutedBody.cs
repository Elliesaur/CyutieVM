using CyutieVM.Core.Generate.Emit;

namespace CyutieVM.Core.Generate.Executed;

/// <summary>One body of an executed kind.</summary>
internal sealed class ExecutedBody
{
    public ExecutedBody(long number, IReadOnlyList<int> order)
    {
        Number = number;
        Order = order;
    }

    /// <summary>Gets the value a record names this body by.</summary>
    public long Number { get; }

    /// <summary>Gets the position of each record field. The kind is first.</summary>
    public IReadOnlyList<int> Order { get; }

    public ApiMethod? Handler { get; set; }
}
