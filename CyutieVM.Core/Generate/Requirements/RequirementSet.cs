namespace CyutieVM.Core.Generate.Requirements;

/// <summary>The requirements of one build's engine with the bounds and needs that the forms read.</summary>
internal sealed class RequirementSet
{
    public static readonly Requirement[] Always =
    [
        Requirement.Program,
        Requirement.Store,
        Requirement.ExtentAndLifetime,
        Requirement.Masking,
        Requirement.Control,
        Requirement.Seed,
        Requirement.Progress,

        // The entry is one activation and one host call.
        Requirement.Activation,
        Requirement.Boundary
    ];

    private readonly HashSet<Requirement> _members;
    private readonly Dictionary<string, int> _positions = new(StringComparer.Ordinal);

    private RequirementSet(
        HashSet<Requirement> members,
        int activationBound,
        int hostCallCount,
        FaultChains faults,
        IReadOnlyList<CrossedShape> crossed,
        ProgramNeeds needs,
        int levelsRequested,
        int typesNamed,
        int suspensionBound)
    {
        _members = members;
        ActivationBound = activationBound;
        LevelsRequested = levelsRequested;
        TypesNamed = typesNamed;
        SuspensionBound = suspensionBound;
        HostCallCount = hostCallCount;
        Faults = faults;
        Crossed = crossed;
        Needed = needs;
        Members = [.. Enum.GetValues<Requirement>().Where(members.Contains)];

        for (var at = 0; at < crossed.Count; at++) _positions[crossed[at].Named] = at;
    }

    public int ActivationBound { get; }

    /// <summary>
    ///     Gets the number of host calls the engine implements, including the entry the program does not name.
    /// </summary>
    public int HostCallCount { get; }

    public FaultChains Faults { get; }

    public IReadOnlyList<CrossedShape> Crossed { get; }

    public ProgramNeeds Needed { get; }

    /// <summary>Gets how many more engines run inside or around this one. An inner engine counts as one.</summary>
    public int LevelsRequested { get; }

    public int TypesNamed { get; }

    /// <summary>Gets the proven number of suspensions open at once. Zero means none is proven.</summary>
    public int SuspensionBound { get; }

    /// <summary>Gets the members in the order <see cref="Requirement" /> declares them.</summary>
    public IReadOnlyCollection<Requirement> Members { get; }

    public static RequirementSet Derive(ProgramFacts facts, CompileOptions options, FaultChains faults)
    {
        HashSet<Requirement> members = [.. Always];

        if (facts.AnyHostReference || facts.AnyReferenceComparison || facts.AnyTypeQuestion)
            members.Add(Requirement.Identity);

        if (facts.AnyClause || facts.AnyFaultingOperation)
            members.Add(Requirement.Faults);

        if (facts.AnySuspension)
            members.Add(Requirement.Suspension);

        AddReadiness(members, options);

        return new RequirementSet(
            members, facts.DeepestActivation, facts.HostCalls + 1, faults, facts.Crossed, facts.Needed,
            LevelsBeside(options), 0, 0);
    }

    public static RequirementSet FromScan(ModuleFacts scan, CompileOptions options)
    {
        HashSet<Requirement> members = [.. Always];

        if (scan.AnyDistinction) members.Add(Requirement.Identity);

        if (scan.AnyFault) members.Add(Requirement.Faults);

        if (scan.AnySuspension) members.Add(Requirement.Suspension);

        AddReadiness(members, options);

        if (scan.AnyConcurrentEntry) members.Add(Requirement.Isolation);

        return new RequirementSet(
            members, ProgramFacts.UnboundedActivation, 1, FaultChains.Raised, [], ProgramNeeds.Nothing,
            LevelsBeside(options), scan.TypesNamed, scan.SuspensionBound);
    }

    public RequirementSet Fitting(ProgramFacts? measured, FaultChains faults, int hostCalls)
    {
        return measured is null
            ? new RequirementSet(
                [.. _members], ProgramFacts.UnboundedActivation, hostCalls, faults, [], ProgramNeeds.Nothing,
                LevelsRequested, TypesNamed, SuspensionBound)
            : new RequirementSet(
                [.. _members], measured.DeepestActivation, measured.HostCalls + 1, faults, measured.Crossed,
                measured.Needed, LevelsRequested, TypesNamed, SuspensionBound);
    }

    public static RequirementSet Of(
        IReadOnlyCollection<Requirement> members,
        int activationBound,
        int hostCallCount,
        FaultChains? faults = null,
        IReadOnlyList<CrossedShape>? crossed = null,
        ProgramNeeds? needs = null,
        int levelsRequested = 0,
        int typesNamed = 0,
        int suspensionBound = 0)
    {
        return new RequirementSet(
            [.. members], activationBound, hostCallCount, faults ?? FaultChains.Raised, crossed ?? [],
            needs ?? ProgramNeeds.Nothing, levelsRequested, typesNamed, suspensionBound);
    }

    public bool Needs(Requirement requirement) => _members.Contains(requirement);

    /// <summary>
    ///     Returns the position of a host member among the host calls. The result is negative for an unknown one.
    /// </summary>
    public int PositionOf(string hostCall)
    {
        return _positions.TryGetValue(hostCall, out var at) ? at : -1;
    }

    public override bool Equals(object? obj)
    {
        return obj is RequirementSet other
            && ActivationBound == other.ActivationBound
            && HostCallCount == other.HostCallCount
            && LevelsRequested == other.LevelsRequested
            && TypesNamed == other.TypesNamed
            && SuspensionBound == other.SuspensionBound
            && SameChains(other.Faults)
            && SameHostCalls(other.Crossed)
            && Needed.Equals(other.Needed)
            && _members.SetEquals(other._members);
    }

    public override int GetHashCode()
    {
        var members = 0;
        foreach (var requirement in _members)
            members |= 1 << (int)requirement;

        return HashCode.Combine(
            HashCode.Combine(members, ActivationBound, HostCallCount, LevelsRequested, TypesNamed, SuspensionBound),
            Faults.Count, Crossed.Count, Needed);
    }

    private bool SameHostCalls(IReadOnlyList<CrossedShape> other)
    {
        if (Crossed.Count != other.Count) return false;

        for (var at = 0; at < Crossed.Count; at++)
            if (!string.Equals(Crossed[at].Named, other[at].Named, StringComparison.Ordinal)
                || Crossed[at].Run != other[at].Run
                || Crossed[at].ReturnsHostObject != other[at].ReturnsHostObject
                || !Crossed[at].ReferenceArguments.SequenceEqual(other[at].ReferenceArguments))
                return false;

        return true;
    }

    private bool SameChains(FaultChains other)
    {
        if (Faults.Count != other.Count) return false;

        for (var name = 0; name < Faults.Count; name++)
            if (Faults.Above(name) != other.Above(name)
                || !string.Equals(Faults.Thrown(name), other.Thrown(name), StringComparison.Ordinal))
                return false;

        return true;
    }

    private static int LevelsBeside(CompileOptions options)
    {
        return options.FeedsNextLevel ? Math.Max(1, options.DeepestLevel) : options.DeepestLevel;
    }

    private static void AddReadiness(HashSet<Requirement> members, CompileOptions options)
    {
        if (options.StagesRegions) members.Add(Requirement.Readiness);
    }
}
