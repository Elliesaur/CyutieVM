using CyutieVM.Core.Compile.Scheduling;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Assigns syscall indices to external methods.</summary>
internal sealed class ExternalResolver
{
    /// <summary>Creates a resolver whose indices start above the build's own services.</summary>
    public ExternalResolver(BoundaryLayout boundary)
        : this(
            new FirstRequestedNumbering<ExternalMethodRef, ExternalCallInfo>(
                (boundary).FirstExternal),
            new FirstRequestedNumbering<ExternalTypeRef, ExternalTypeInfo>(0))
    {
    }

    private ExternalResolver(
        FirstRequestedNumbering<ExternalMethodRef, ExternalCallInfo> calling,
        FirstRequestedNumbering<ExternalTypeRef, ExternalTypeInfo> typing)
    {
        Calling = calling;
        Typing = typing;
    }

    /// <summary>Gets the metadata identity of each external call by syscall index.</summary>
    public IReadOnlyDictionary<int, ExternalMethodRef> References =>
        Calls.ToDictionary(pair => pair.Key, pair => pair.Value.Reference);

    /// <summary>Gets each external call by syscall index.</summary>
    public IReadOnlyDictionary<int, ExternalCallInfo> Calls => Calling.ByNumber;

    public IReadOnlyDictionary<int, ExternalTypeInfo> Types => Typing.ByNumber;

    /// <summary>Gets the numbering of calls. Passes compiled on several threads read it.</summary>
    internal FirstRequestedNumbering<ExternalMethodRef, ExternalCallInfo> Calling { get; }

    /// <summary>Gets the numbering of types. Passes compiled on several threads read it.</summary>
    internal FirstRequestedNumbering<ExternalTypeRef, ExternalTypeInfo> Typing { get; }

    public int ResolveType(ExternalTypeInfo type)
    {
        if (type.Reference is null) throw new ArgumentNullException(nameof(type));

        return Typing.NumberOf(type.Reference, type)
               ?? throw new InvalidOperationException("A resolver holds every type a program tests against.");
    }

    public int Resolve(ExternalCallInfo call)
    {
        return Calling.NumberOf(call.Reference, call)
               ?? throw new InvalidOperationException("A resolver needs every host call of the program.");
    }

    internal static ExternalResolver Over(
        FirstRequestedNumbering<ExternalMethodRef, ExternalCallInfo> calling,
        FirstRequestedNumbering<ExternalTypeRef, ExternalTypeInfo> typing)
    {
        return new ExternalResolver(
            calling,
            typing);
    }
}
