using CyutieVM.Core.Front.ExceptionHandling;

namespace CyutieVM.Core.Compile.ExceptionHandling;

/// <summary>A handler entry addressed in compiled instructions.</summary>
internal sealed class HandlerEntry
{
    public required HandlerKind Kind { get; init; }

    public required int ProtectedStart { get; init; }

    public required int ProtectedEnd { get; init; }

    public required int HandlerAddress { get; init; }

    public int FilterAddress { get; init; }

    public int TypeToken { get; init; }
}
