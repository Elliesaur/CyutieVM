namespace CyutieVM.Core.Select;

/// <summary>Represents a lowered comparison that no longer depends on its operands.</summary>
internal sealed class CollapsedComparisonException : Exception
{
    public CollapsedComparisonException(string reason)
        : base(reason)
    {
    }
}
