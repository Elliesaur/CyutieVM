using AsmResolver.DotNet;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Represents a compile-time descriptor for a call to the host CLR.</summary>
internal sealed record ExternalCallInfo(ExternalMethodRef Reference, IMethodDescriptor? Descriptor = null)
{
    public int ArgCount => Reference.ArgCount;

    public bool IsInstanceMethod => Reference.IsInstance;

    public HostCallKind HostCall { get; init; } = HostCallKind.Host;

    /// <summary>
    ///     Gets the argument positions that never contain a box or an object or delegate of the program. Positions
    ///     count as in <see cref="ArgCount" />.
    /// </summary>
    public IReadOnlySet<int> WithoutProgramObjects { get; init; } = new HashSet<int>();
}
