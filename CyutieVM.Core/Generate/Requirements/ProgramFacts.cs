using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Requirements;

/// <summary>The facts about compiled programs that a requirement set is derived from.</summary>
internal sealed class ProgramFacts
{
    /// <summary>The depth used when no compile can bound how deeply the activations nest.</summary>
    public const int UnboundedActivation = int.MaxValue;

    private ProgramFacts()
    {
    }

    /// <summary>
    ///     Gets whether the program enters a region whose pending work a discarded activation still has to do.
    /// </summary>
    public bool AnyClause { get; private init; }

    public bool AnyFaultingOperation { get; private init; }

    public bool AnySuspension { get; private init; }

    public bool AnyHostReference { get; private init; }

    public bool AnyReferenceComparison { get; private init; }

    public bool AnyTypeQuestion { get; private init; }

    public int DeepestActivation { get; private init; }

    /// <summary>Gets the number of sites that call the host. A site in a loop counts once.</summary>
    public int HostCalls { get; private init; }

    /// <summary>Gets the positions of the programs the host reaches by entry or by invocation.</summary>
    public IReadOnlySet<int> Reached { get; private init; } = new HashSet<int>();

    public ProgramNeeds Needed { get; private init; } = ProgramNeeds.Nothing;

    /// <summary>Gets the host calls the programs name that the host does not provide.</summary>
    public IReadOnlyList<CrossedShape> Crossed { get; private init; } = [];

    public static ProgramFacts Scan(
        IReadOnlyList<MeaningProgram> programs,
        IReadOnlyCollection<string>? provided = null,
        IReadOnlyList<PooledText>? literals = null,
        long memory = 0,
        int guarded = 0,
        long laid = 0,
        IReadOnlyCollection<int>? sealedPrograms = null,
        int executed = 0)
    {
        if (programs.Count == 0)
            throw new InvalidOperationException("A compile has no programs and no entry to derive from.");

        var stated = Deduplicate(programs, out var at);
        var calls = Calls(stated, at, out var anyUnnamedCallee);
        var entered = Entered(stated, calls);

        var anyClause = false;
        var anyFaultingOperation = false;
        var anySuspension = false;
        var anyHostReference = false;
        var anyReferenceComparison = false;
        var anyTypeQuestion = false;
        var hostCalls = 0;
        HashSet<string> served = new(provided ?? [], StringComparer.Ordinal);
        HashSet<string> named = new(StringComparer.Ordinal);
        List<CrossedShape> crossed = [];

        for (var index = 0; index < stated.Count; index++)
        {
            var program = stated[index];
            anySuspension |= program.Suspends;

            if (entered[index])
                foreach (var parameter in program.Parameters)
                    anyHostReference |= parameter.Type.IsReference;

            foreach (var operation in program.Operations)
            {
                // A raise always faults. A divide or a remainder can fault even when no lifter set CanFault.
                anyFaultingOperation |= operation.CanFault
                    || operation.Effect is MeaningEffect.Raise
                        or MeaningEffect.Divide
                        or MeaningEffect.Remainder;

                switch (operation.Effect)
                {
                    case MeaningEffect.Enter:
                    case MeaningEffect.Leave:
                    case MeaningEffect.Hold:
                    case MeaningEffect.Accept:
                        anyClause = true;
                        break;

                    // The host call of a suspension or resumption belongs to the build and counts like a plain one.
                    case MeaningEffect.Suspend:
                    case MeaningEffect.Resume:
                        anySuspension = true;
                        if (operation.HostCall is not { } told) break;

                        hostCalls++;
                        if (!served.Contains(told) && named.Add(told))
                            crossed.Add(CrossedShape.Of(told, operation));

                        break;

                    case MeaningEffect.Distinguish:
                        anyTypeQuestion = true;
                        break;

                    case MeaningEffect.Compare:
                        anyReferenceComparison |= ReadsReference(operation);
                        break;

                    case MeaningEffect.Cross:
                        hostCalls++;
                        anyHostReference |= ReadsReference(operation)
                            || PassesHostObject(operation)
                            || CrossedShape.CallReturnsHostObject(operation);
                        if (operation.HostCall is { } far
                            && !served.Contains(far)
                            && !EngineHostCalls.Handles(far)
                            && named.Add(far))
                            crossed.Add(CrossedShape.Of(far, operation));
                        break;
                }
            }
        }

        var deepest = anyUnnamedCallee ? UnboundedActivation : Deepest(stated, at, calls);

        return new ProgramFacts
        {
            AnyClause = anyClause,
            AnyFaultingOperation = anyFaultingOperation,
            AnySuspension = anySuspension,
            AnyHostReference = anyHostReference,
            AnyReferenceComparison = anyReferenceComparison,
            AnyTypeQuestion = anyTypeQuestion,
            DeepestActivation = deepest,
            HostCalls = hostCalls,
            Crossed = crossed,
            Reached = Reaching(stated, calls, entered),
            Needed = ProgramNeeds.Scan(
                programs, literals ?? [], memory, guarded, deepest, laid, sealedPrograms, executed)
        };
    }

    /// <summary>Returns the positions of the receivers a program names on operations but has no region for.</summary>
    public static IReadOnlyList<int> ReceivedApart(MeaningProgram program)
    {
        if (program.Regions.Count > 0) return [];

        SortedSet<int> named = [];
        foreach (var operation in program.Operations)
            if (operation.Handler is { } handler)
                named.Add(handler);

        return [.. named];
    }

    private static HashSet<int> Reaching(
        IReadOnlyList<MeaningProgram> stated, List<int>[] calls, bool[] entered)
    {
        HashSet<int> places = [];
        Stack<int> walk = new();
        for (var index = 0; index < stated.Count; index++)
            if (entered[index] && places.Add(index))
                walk.Push(index);

        while (walk.Count > 0)
            foreach (var called in calls[walk.Pop()])
                if (places.Add(called))
                    walk.Push(called);

        HashSet<int> reached = [];
        foreach (var place in places) reached.Add(stated[place].Id);

        return reached;
    }

    private static bool PassesHostObject(MeaningOp operation)
    {
        if (operation.HostObjectArguments is not { } passed) return false;

        foreach (var held in passed)
            if (held)
                return true;

        return false;
    }

    private static bool ReadsReference(MeaningOp operation)
    {
        foreach (var operand in operation.Operands)
            if (operand.Type.IsReference)
                return true;

        return false;
    }

    private static IReadOnlyList<MeaningProgram> Deduplicate(
        IReadOnlyList<MeaningProgram> programs, out Dictionary<int, int> at)
    {
        Dictionary<int, MeaningProgram> held = [];
        foreach (var program in programs)
            if (!held.TryGetValue(program.Id, out var already) || (program.IsEntry && !already.IsEntry))
                held[program.Id] = program;

        List<MeaningProgram> stated = [];
        at = [];
        foreach (var position in held.Keys.Order())
        {
            at[position] = stated.Count;
            stated.Add(held[position]);
        }

        return stated;
    }

    private static List<int>[] Calls(
        IReadOnlyList<MeaningProgram> programs, Dictionary<int, int> at, out bool anyUnnamedCallee)
    {
        anyUnnamedCallee = false;
        var calls = new List<int>[programs.Count];
        for (var index = 0; index < programs.Count; index++)
        {
            HashSet<int> called = [];
            foreach (var operation in programs[index].Operations)
            {
                int? named;
                if (operation.Effect is MeaningEffect.Invoke)
                    named = operation.Callee;
                else if (operation.Enters is { } entered)
                    named = entered;
                else
                    continue;

                // A callee that cannot be named or that no lift described leaves the depth unknown.
                if (named is not { } callee || !at.TryGetValue(callee, out var position))
                {
                    anyUnnamedCallee = true;
                    continue;
                }

                called.Add(position);
            }

            calls[index] = [.. called.Order()];
        }

        return calls;
    }

    private static bool[] Entered(IReadOnlyList<MeaningProgram> programs, List<int>[] calls)
    {
        var invoked = new bool[programs.Count];
        foreach (var called in calls)
            foreach (var position in called)
                invoked[position] = true;

        var entered = new bool[programs.Count];
        var marked = false;
        for (var index = 0; index < programs.Count; index++)
        {
            entered[index] = programs[index].IsEntry;
            marked |= entered[index];
        }

        if (marked)
            return entered;

        // Without a marked entry, the first program and every uninvoked one count as entries.
        for (var index = 0; index < programs.Count; index++)
            entered[index] = index == 0 || !invoked[index];

        return entered;
    }

    private static int Deepest(
        IReadOnlyList<MeaningProgram> programs, Dictionary<int, int> at, List<int>[] calls)
    {
        if (Depths(calls) is not { } depths) return UnboundedActivation;

        long deepest = depths.Max();
        HashSet<int> resumed = [];
        foreach (var program in programs)
            foreach (var operation in program.Operations)
            {
                if (operation.Effect is not MeaningEffect.Suspend) continue;
                if (operation.Resumption is not { } named || !at.TryGetValue(named, out var position))
                    return UnboundedActivation;

                if (resumed.Add(position)) deepest += depths[position];
            }

        // A filter runs on top of the activations beneath the fault. The chain it adds is at most as long as the
        // longest chain.
        if (programs.Any(program => program.Regions.Any(region => region.Filter is not null))) deepest *= 2;

        return deepest < UnboundedActivation ? (int)deepest : UnboundedActivation;
    }

    private static int[]? Depths(List<int>[] calls)
    {
        var callers = new List<int>[calls.Length];
        for (var index = 0; index < calls.Length; index++)
            callers[index] = [];

        var pending = new int[calls.Length];
        for (var index = 0; index < calls.Length; index++)
        {
            pending[index] = calls[index].Count;
            foreach (var called in calls[index])
                callers[called].Add(index);
        }

        var settled = new Queue<int>();
        for (var index = 0; index < calls.Length; index++)
            if (pending[index] == 0)
                settled.Enqueue(index);

        var depths = new int[calls.Length];
        var counted = 0;
        while (settled.Count > 0)
        {
            var index = settled.Dequeue();
            counted++;

            var below = 0;
            foreach (var called in calls[index])
                if (depths[called] > below)
                    below = depths[called];

            depths[index] = below + 1;

            foreach (var caller in callers[index])
                if (--pending[caller] == 0)
                    settled.Enqueue(caller);
        }

        // A program whose callees never all resolved lies on a cycle. Only a run can tell how deep it nests.
        return counted == calls.Length ? depths : null;
    }
}
