using AsmResolver.DotNet;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Lift;

internal sealed class MeaningLiftTally
{
    private readonly Dictionary<MeaningEffect, int> _effects = [];
    private readonly Dictionary<string, int> _reasons = [];
    private readonly List<MeaningProgram> _programs = [];
    private readonly Dictionary<string, IMethodDescriptor> _reached = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _kept = new(StringComparer.Ordinal);
    private int _declined;

    /// <summary>Maps the name of each lifted host call to the host member it reaches.</summary>
    public IReadOnlyDictionary<string, IMethodDescriptor> Reached => _reached;

    public FaultChains Faults { get; private set; } = FaultChains.Raised;

    public DissolvedObjects Dissolved { get; private set; } = DissolvedObjects.None;

    public int Lifted { get; private set; }

    /// <summary>Gets the number of methods the lift declined in this pass plus those kept out of it.</summary>
    public int Refused => _declined + _kept.Count;

    public int Operations { get; private set; }

    public int Suspending { get; private set; }

    public IReadOnlyList<MeaningProgram> Programs => _programs;

    public IReadOnlyDictionary<MeaningEffect, int> Effects => _effects;

    public IReadOnlyDictionary<string, int> Reasons
    {
        get
        {
            var reasons = new Dictionary<string, int>(_reasons, StringComparer.Ordinal);
            foreach (var reason in _kept.Values)
                reasons[reason] = reasons.TryGetValue(reason, out var already) ? already + 1 : 1;

            return reasons;
        }
    }

    /// <summary>Maps each method kept as CLR code to the reason the lift could not express it.</summary>
    public IReadOnlyDictionary<string, string> ClrMethods => _kept;

    /// <summary>Clears what an earlier pass recorded.</summary>
    public void Pass()
    {
        _effects.Clear();
        _reasons.Clear();
        _programs.Clear();
        Lifted = 0;
        _declined = 0;
        Operations = 0;
        Suspending = 0;
    }

    /// <summary>Clears the methods an earlier retry loop kept.</summary>
    public void Retries()
    {
        _kept.Clear();
    }

    public void RecordClrMethod(string method, string reason)
    {
        _kept[method] = reason;
    }

    public void Reaches(string hostCall, IMethodDescriptor member)
    {
        _reached[hostCall] = member;
    }

    public void Dissolves(DissolvedObjects dissolved)
    {
        Dissolved = dissolved;
    }

    /// <summary>Records the faults this build names before each pass over a method set is lifted.</summary>
    public void Naming(FaultChains chains)
    {
        if (!chains.Extends(Faults))
            throw new InvalidOperationException(
                "This pass gives fault names to positions that an earlier pass used for other faults. A name would "
                + "refer to different faults in different programs.");

        Faults = chains;
    }

    public void Add(MeaningProgram program)
    {
        Lifted++;
        _programs.Add(program);
        Operations += program.Operations.Count;
        if (program.Suspends)
            Suspending++;

        foreach (var operation in program.Operations)
            _effects[operation.Effect] =
                _effects.TryGetValue(operation.Effect, out var already) ? already + 1 : 1;
    }

    public void Declined(string reason)
    {
        _declined++;
        _reasons[reason] = _reasons.TryGetValue(reason, out var already) ? already + 1 : 1;
    }

    public void Absorb(MeaningLiftTally method)
    {
        foreach (var program in method._programs) Add(program);
        foreach (var (reason, count) in method._reasons)
        {
            _declined += count;
            _reasons[reason] = _reasons.TryGetValue(reason, out var already) ? already + count : count;
        }

        foreach (var (hostCall, member) in method._reached) _reached[hostCall] = member;
    }
}
