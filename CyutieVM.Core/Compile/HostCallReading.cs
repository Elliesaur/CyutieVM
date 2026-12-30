using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Scheduling;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Lift;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Boundary;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile;

/// <summary>Reads the target of each host call in one method for its lift into meaning.</summary>
internal sealed class HostCallReading : IHostCallReader
{
    private readonly EngineAcceptance _accepts;
    private readonly BoundaryLayout _boundary;
    private readonly CalleeResolution? _callees;
    private readonly ExternalResolver _externals;
    private readonly CompileReads? _reads;
    private readonly MeaningLiftTally _tally;

    public HostCallReading(
        ExternalResolver externals,
        MeaningLiftTally tally,
        BoundaryLayout boundary,
        EngineAcceptance accepts,
        CalleeResolution? callees,
        CompileReads? reads = null)
    {
        _externals = externals;
        _tally = tally;
        _boundary = boundary;
        _accepts = accepts;
        _callees = callees;
        _reads = reads;
    }

    public string? NameOf(int index)
    {
        if (!_externals.Calls.TryGetValue(index, out var hostCall))
            return Boundaries.ServiceAt(index, _boundary);

        if (hostCall.Descriptor is not { } descriptor) return null;

        // A kept method is renamed later. The program still refers to the name it had during the lift.
        var named = hostCall.Reference.Directly ? descriptor.FullName + HostCallee.Directly : descriptor.FullName;
        _tally.Reaches(named, descriptor);

        return named;
    }

    public bool ReturnsReference(int index)
    {
        if (_externals.Calls.TryGetValue(index, out var hostCall))
            return hostCall.Descriptor is { } descriptor && HostCallee.ReturnsReference(descriptor);

        return Boundaries.ServiceAt(index, _boundary) is { } service
               && Boundaries.ReturnsHostObject(service);
    }

    public IReadOnlyList<bool>? HostObjectFlags(int index, IReadOnlyList<MeaningValue> operands)
    {
        if (_externals.Calls.TryGetValue(index, out var hostCall))
            return hostCall.Descriptor is { } descriptor ? HostCallee.HostObjectArguments(descriptor) : null;

        if (Boundaries.ServiceAt(index, _boundary) is not { } service) return null;

        var stated = Boundaries.GetHostObjectFlags(service);
        var run = operands.Count - stated.Count;

        return run >= 1 && run <= Boundaries.RunOf(service) && Running(operands[0]) is { } held
            ? [.. stated, .. Enumerable.Repeat(held, run)]
            : stated;
    }

    /// <summary>Gets the program a placeholder host call enters.</summary>
    public int? Entering(int index)
    {
        if (!_externals.Calls.TryGetValue(index, out var hostCall)) return null;

        if (hostCall.Descriptor is not { } descriptor || HostCallee.ResumedBy(descriptor) is not { } resumes)
            return null;

        return _reads is null ? _callees?.SlotOf(resumes) : _reads.Read(sources => sources.Callees.SlotOf(resumes));
    }

    /// <summary>Determines whether the heap may be collected during one host call.</summary>
    public bool Collects(int index)
    {
        return _reads is null
            ? Collects(_accepts, index)
            : _reads.Read(sources => Collects(sources.Engine.Accepts, index));
    }

    /// <summary>Determines which values and results of one host call may refer to an engine location.</summary>
    public (IReadOnlyList<bool>? Words, bool ReturnsHostObject)? GetLocationReferences(int index)
    {
        if (!_externals.Calls.TryGetValue(index, out var hostCall) || hostCall.Descriptor is not { } descriptor)
            return null;

        var words = hostCall.Reference.DistinguishedArguments;
        var returnsHostObject = HostCallee.GetLocatable(descriptor, _accepts.HolderTypes)?.ReturnsHostObject ?? false;

        return words.Contains(true) || returnsHostObject ? (words, returnsHostObject) : null;
    }

    private static bool Collects(EngineAcceptance accepts, int index)
    {
        if (!accepts.CollectsHeap) return false;

        return index == accepts.AllocCall || accepts.CollectAtEveryCall;
    }

    private bool? Running(MeaningValue named)
    {
        if (named is not { Lifetime: LifetimeClass.Constant, Program: null } ordinal) return null;

        return _externals.Types.TryGetValue((int)ordinal.Bits, out var element)
            ? !HostArrayArgument.IsPassedAsNumber(element.Descriptor)
            : null;
    }
}
