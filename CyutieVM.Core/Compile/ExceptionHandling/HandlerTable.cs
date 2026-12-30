namespace CyutieVM.Core.Compile.ExceptionHandling;

/// <summary>The table of handler entries. Compiled methods leave it empty.</summary>
internal sealed class HandlerTable
{
    public required IReadOnlyList<HandlerEntry> Entries { get; init; }
}
