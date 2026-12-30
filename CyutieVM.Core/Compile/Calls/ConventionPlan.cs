using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Compile.Scheduling;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Represents which methods share a calling convention.</summary>
internal sealed class ConventionPlan
{
    private readonly IReadOnlyDictionary<string, int> _indirectConventions;
    private readonly IReadOnlyDictionary<IMethodDescriptor, VirtualCallInfo> _virtualCalls;
    private readonly CompileReads? _reads;
    private readonly IReadOnlyDictionary<int, int> _overrides;
    private readonly IReadOnlySet<string> _constructedDelegates = new HashSet<string>(StringComparer.Ordinal);
    private readonly IReadOnlySet<string> _delegatesAsObjects = new HashSet<string>(StringComparer.Ordinal);
    private readonly bool _sharesDelegateCode;
    private readonly bool _receivesHostDelegates;

    public ConventionPlan(
        IReadOnlyDictionary<int, int> overrides,
        IReadOnlyDictionary<IMethodDescriptor, VirtualCallInfo> virtualCalls,
        IReadOnlyDictionary<string, int> indirectConventions)
    {
        _overrides = overrides;
        _virtualCalls = virtualCalls;
        _indirectConventions = indirectConventions;
    }

    private ConventionPlan(ConventionPlan read, CompileReads reads)
    {
        _overrides = read._overrides;
        _virtualCalls = read._virtualCalls;
        _indirectConventions = read._indirectConventions;
        _constructedDelegates = read._constructedDelegates;
        _delegatesAsObjects = read._delegatesAsObjects;
        _sharesDelegateCode = read._sharesDelegateCode;
        _receivesHostDelegates = read._receivesHostDelegates;
        _reads = reads;
    }

    /// <summary>Maps a method's program index to the convention id it shares.</summary>
    public IReadOnlyDictionary<int, int> Overrides =>
        _reads?.Read(static sources => sources.Conventions!.Overrides, Canonical.Of) ?? _overrides;

    public IReadOnlySet<string> ConstructedDelegates
    {
        get => _reads?.Read(static sources => sources.Conventions!.ConstructedDelegates, Canonical.Of)
               ?? _constructedDelegates;
        init => _constructedDelegates = value;
    }

    /// <summary>Gets the delegate types whose instances the program stores as objects.</summary>
    public IReadOnlySet<string> DelegatesAsObjects
    {
        get => _reads?.Read(static sources => sources.Conventions!.DelegatesAsObjects, Canonical.Of)
               ?? _delegatesAsObjects;
        init => _delegatesAsObjects = value;
    }

    /// <summary>Gets whether some method is wrapped by two different delegate types.</summary>
    public bool SharesDelegateCode
    {
        get => _reads?.Read(static sources => sources.Conventions!.SharesDelegateCode, static shares => Canonical.Of(shares))
               ?? _sharesDelegateCode;
        init => _sharesDelegateCode = value;
    }

    public bool ReceivesHostDelegates
    {
        get => _reads?.Read(static sources => sources.Conventions!.ReceivesHostDelegates, static receives => Canonical.Of(receives))
               ?? _receivesHostDelegates;
        init => _receivesHostDelegates = value;
    }

    public VirtualCallInfo? VirtualCallFor(IMethodDescriptor? descriptor)
    {
        if (_reads is not null)
            return _reads.Read(sources => sources.Conventions!.VirtualCallFor(descriptor), Canonical.Of);

        return descriptor is not null ? _virtualCalls.GetValueOrDefault(descriptor) : null;
    }

    public IndirectCallInfo? IndirectCallFor(MethodSignature? signature)
    {
        if (_reads is not null)
            return _reads.Read(sources => sources.Conventions!.IndirectCallFor(signature), Canonical.Of);

        if (signature is null) return null;
        if (CallSignatureKey.For(signature) is not { } key) return null;
        return _indirectConventions.TryGetValue(key, out var conventionId)
            ? new IndirectCallInfo
            {
                ConventionId = conventionId, ArgCount = CallSignatureKey.ArgCountOf(signature)
            }
            : null;
    }

    /// <summary>Creates a view of this plan that records the queries of one method's compile.</summary>
    public ConventionPlan Reading(CompileReads reads)
    {
        return new ConventionPlan(this, reads);
    }
}
