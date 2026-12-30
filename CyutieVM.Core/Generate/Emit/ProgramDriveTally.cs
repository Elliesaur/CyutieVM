using AsmResolver.DotNet;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Store;

namespace CyutieVM.Core.Generate.Emit;

internal sealed class ProgramDriveTally
{
    private readonly Dictionary<MeaningEffect, int> _effects = [];
    private readonly Dictionary<string, int> _reasons = [];
    private readonly Dictionary<string, int> _pathPlain = [];
    private readonly Dictionary<int, ApiMethod> _entries = [];
    private readonly Dictionary<int, IReadOnlyList<ValuePlacement>> _placed = [];
    private readonly HashSet<MethodDefinition> _outsideLoops = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<MethodDefinition> _insideLoops = new(ReferenceEqualityComparer.Instance);

    public int Offered { get; private set; }

    /// <summary>Gets the number of programs the Program form wrote.</summary>
    public int ProgramCount { get; private set; }

    /// <summary>Gets the number of blocks of the written programs that read the path cell.</summary>
    public int PathDependent { get; private set; }

    /// <summary>Gets the count per reason of written blocks that stay plain.</summary>
    public IReadOnlyDictionary<string, int> PathPlain => _pathPlain;

    /// <summary>
    /// Gets the number of temporaries of the written programs that are pushed where they are made and popped where they
    /// are used.
    /// </summary>
    public int Pushed { get; private set; }

    /// <summary>Gets the number of pushed temporaries that a dup copies for two operations.</summary>
    public int Copied { get; private set; }

    /// <summary>Gets the number of pushed temporaries that a swap brings to the top.</summary>
    public int Swapped { get; private set; }

    /// <summary>Gets the number of temporaries of the written programs that stay at a depth in the frame.</summary>
    public int AtDepth { get; private set; }

    /// <summary>Gets the number of sites that read a location and relate the value they take out in place.</summary>
    public int SitesRead { get; private set; }

    /// <summary>Gets the number of sites that write a location and relate the value in place.</summary>
    public int WriteSiteCount { get; private set; }

    /// <summary>
    /// Gets the number of sites with no storage at build time. They use the relating routines over the router.
    /// </summary>
    public int SitesHosted { get; private set; }

    /// <summary>Gets the names of the callers that use the relating routines over the router.</summary>
    public IReadOnlyList<string> HostedBy { get; private set; } = [];

    /// <summary>Gets the number of programs the drive did not write.</summary>
    public int Refused { get; private set; }

    /// <summary>Gets the number of offered programs that a running host reaches.</summary>
    public int Reached { get; private set; }

    /// <summary>Gets the number of operations written through the surface for their effect.</summary>
    public int Operations { get; private set; }

    /// <summary>Gets the number of operations and inputs that stay as they are and that no surface wrote.</summary>
    public int Unwritten { get; private set; }

    public int InputReadCount { get; private set; }

    /// <summary>
    /// Gets the number of programs whose material was placed where the chosen Program form's reader reads it.
    /// </summary>
    public int KeyBytes { get; private set; }

    /// <summary>Gets the number of programs stored as records that a handler of their kind runs.</summary>
    public int Executed { get; private set; }

    /// <summary>Gets the operation count of each learned pattern in the order learned.</summary>
    public IReadOnlyList<int> Patterns { get; private set; } = [];

    /// <summary>Gets the number of operations of the executed programs that the learned patterns run.</summary>
    public int PatternsCover { get; private set; }

    /// <summary>Gets the number of values the steps of the learned patterns' handlers pass to one another.</summary>
    public int PatternsPassed { get; private set; }

    /// <summary>Gets the number of results the learned patterns' handlers do not store.</summary>
    public int PatternsDropped { get; private set; }

    /// <summary>
    /// Gets the location counting the programs a walk is inside. It never exceeds <see cref="Deepest" />.
    /// </summary>
    public ApiState? Nested { get; private set; }

    /// <summary>Gets the location recording the number of programs the deepest walk has been inside.</summary>
    public ApiState? Deepest { get; private set; }

    /// <summary>Gets the number of locations the chosen Program form's writer declared of its own.</summary>
    public int Declared { get; private set; }

    /// <summary>Gets the number of strings in this build's programs whose characters the engine writes.</summary>
    public int Strings { get; private set; }

    /// <summary>Gets whether the entry recovers the seed.</summary>
    public bool Recovered { get; private set; }

    /// <summary>Gets whether the sign of a negative number is written.</summary>
    public bool Signed { get; private set; }

    public int Regions { get; private set; }

    /// <summary>Gets the number of regions the Faults form was given a value for.</summary>
    public int RegionValueCount { get; private set; }

    /// <summary>Gets the entry routine of each entry shaped program by program position.</summary>
    public IReadOnlyDictionary<int, ApiMethod> Entries => _entries;

    /// <summary>Gets where the Store form put each value by program position.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<ValuePlacement>> Placements => _placed;

    public IReadOnlyDictionary<string, int> Reasons => _reasons;

    public void Nesting(ApiState nested, ApiState deepest)
    {
        Nested = nested;
        Deepest = deepest;
    }

    public void CountSites(IReadOnlyList<ApiMethod> access)
    {
        if (access.Count != 2
            || StorePorts.Behind(access[StoreRoutines.Read]) is not { } reads
            || StorePorts.Behind(access[StoreRoutines.Write]) is not { } writes)
            return;

        SitesRead = reads.Sites;
        WriteSiteCount = writes.Sites;
        SitesHosted = reads.HostedSites + writes.HostedSites;
        HostedBy = [.. reads.HostedBy];
    }

    public void Offer()
    {
        Offered++;
    }

    public void Reaches(int programs)
    {
        Reached = programs;
    }

    public void Wrote()
    {
        ProgramCount++;
    }

    public void Paths(int chosen, IReadOnlyDictionary<string, int> plain)
    {
        PathDependent += chosen;
        foreach (var (reason, blocks) in plain)
            _pathPlain[reason] = _pathPlain.TryGetValue(reason, out var already) ? already + blocks : blocks;
    }

    public void Pushes(int pushed, int copied, int swapped, int atDepth)
    {
        Pushed += pushed;
        Copied += copied;
        Swapped += swapped;
        AtDepth += atDepth;
    }

    public void Learned(IReadOnlyList<int> lengths, int covered)
    {
        Patterns = lengths;
        PatternsCover = covered;
    }

    public void RecordPassed(int passed, int dropped)
    {
        PatternsPassed += passed;
        PatternsDropped += dropped;
    }

    public void Executes()
    {
        Executed++;
    }

    /// <summary>Records one program whose material was placed where that form's reader reads it.</summary>
    public void RecordRegions()
    {
        KeyBytes++;
    }

    public void AddLocations(int locations)
    {
        Declared += locations;
    }

    public void RecordInputRead()
    {
        InputReadCount++;
    }

    /// <summary>Gets the routines with only operations that run once per entry from the host.</summary>
    public IReadOnlySet<MethodDefinition> OutsideLoops
    {
        get
        {
            var outside = new HashSet<MethodDefinition>(_outsideLoops, ReferenceEqualityComparer.Instance);
            outside.ExceptWith(_insideLoops);

            return outside;
        }
    }

    public void RecordRoutine(MethodDefinition routine, bool repeated)
    {
        (repeated ? _insideLoops : _outsideLoops).Add(routine);
    }

    public void RecordOperation(MeaningEffect effect)
    {
        Operations++;
        _effects[effect] = _effects.TryGetValue(effect, out var already) ? already + 1 : 1;
    }

    public void Declined(string reason)
    {
        Refused++;
        Counted(reason);
    }

    public void RecordRefusal(string reason)
    {
        Unwritten++;
        Counted(reason);
    }

    public void Pooled(int strings)
    {
        Strings = strings;
    }

    public void Recovers()
    {
        Recovered = true;
    }

    public void Signs()
    {
        Signed = true;
    }

    public void RecordRegions(int stated, int laid)
    {
        Regions = stated;
        RegionValueCount = laid;
    }

    public void Enters(int program, ApiMethod entry)
    {
        if (!_entries.TryAdd(program, entry))
            throw new EmissionException(
                $"Program {program} is entered through {_entries[program]} and {entry} is a second entry into one "
                + "program.");
    }

    public void Places(int program, IReadOnlyDictionary<MeaningValue, ValuePlacement> placements)
    {
        _placed[program] = [.. placements.Values];
    }

    private void Counted(string reason)
    {
        _reasons[reason] = _reasons.TryGetValue(reason, out var already) ? already + 1 : 1;
    }
}
