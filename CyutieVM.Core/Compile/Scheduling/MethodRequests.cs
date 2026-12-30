using CyutieVM.Core.Compile.Calls;

namespace CyutieVM.Core.Compile.Scheduling;

/// <summary>What one method's compile requested from each numbering of a pass in the order requested.</summary>
internal sealed record MethodRequests
{
    public static MethodRequests None { get; } = new()
    {
        Literals = [],
        Calls = [],
        Types = [],
        Kinds = []
    };

    public required IReadOnlyList<(PoolLiteral Key, PoolLiteral Value)> Literals { get; init; }

    public required IReadOnlyList<(ExternalMethodRef Key, ExternalCallInfo Value)> Calls { get; init; }

    public required IReadOnlyList<(ExternalTypeRef Key, ExternalTypeInfo Value)> Types { get; init; }

    /// <summary>Gets each type whose Identity form number it requested.</summary>
    public required IReadOnlyList<(int Key, int Value)> Kinds { get; init; }
}
