namespace CyutieVM.Core.Generate.Meaning;

/// <summary>Represents one method by its meaning. It names no cell, register, opcode or offset.</summary>
internal sealed class MeaningProgram
{
    /// <summary>The most faulting host calls that one block or the blocks of one routine may contain.</summary>
    public const int FaultingHostCallsPerBlock = 8;

    private int[]? _blocks;

    /// <summary>Gets the position of this program in the program list.</summary>
    public required int Id { get; init; }

    /// <summary>Gets the operations. Destinations are indices into this list.</summary>
    public IReadOnlyList<MeaningOp> Operations { get; init; } = [];

    /// <summary>Gets the regions around the operations from the innermost out.</summary>
    public IReadOnlyList<MeaningRegion> Regions { get; init; } = [];

    public IReadOnlyList<MeaningValue> Parameters { get; init; } = [];

    /// <summary>Gets how many of <see cref="Parameters" /> no caller supplies. They are the last ones.</summary>
    public int Shared { get; init; }

    /// <summary>Gets the name of the method this program was lifted from or <c>null</c> if unknown.</summary>
    public string? Named { get; init; }

    public int Arguments => Parameters.Count - Shared;

    public IReadOnlyList<bool> HostArguments { get; init; } = [];

    /// <summary>Gets whether the host reads the program's result as an object and binds a holder to it.</summary>
    public bool ReturnsHostObject { get; init; }

    public MeaningValue? Result { get; init; }

    public bool Suspends { get; init; }

    /// <summary>Gets the cells of the state machine the method runs or <c>null</c> if it runs none.</summary>
    public MachineCells? Machine { get; init; }

    public bool IsTypeInitializer { get; init; }

    /// <summary>Gets the values the method uses without obtaining them. They outlive any one activation.</summary>
    public IReadOnlyList<MeaningValue> Reaches { get; init; } = [];

    /// <summary>Gets how many positions of its own run one activation of the method points into.</summary>
    public int AddressedPositions { get; init; }

    public bool IsEntry { get; init; }

    /// <summary>Throws when an operation names a form decision.</summary>
    public void AssertFormFree()
    {
        if (Shared < 0 || Shared > Parameters.Count)
            throw new InvalidOperationException(
                $"This program receives {Parameters.Count} values and declares {Shared} of them as values no "
                + "caller supplies.");

        HashSet<MeaningValue> defined = [.. Parameters, .. Reaches];
        foreach (var operation in Operations)
            if (operation.Result is { } result)
                defined.Add(result);

        foreach (var reached in Reaches)
            if (reached.Lifetime is not LifetimeClass.Dynamic)
                throw new InvalidOperationException(
                    $"Value {reached.Id} is reached without being allocated and is not dynamic. No other activation "
                    + "holds it.");

        for (var index = 0; index < Operations.Count; index++)
        {
            var operation = Operations[index];
            if (operation.Effect is MeaningEffect.Convert && operation.ConvertsTo is null)
                throw new InvalidOperationException($"Operation {index} converts a value and names no type.");

            foreach (var operand in operation.Operands)
            {
                if (operand.Lifetime is not LifetimeClass.Constant && !defined.Contains(operand))
                    throw new InvalidOperationException(
                        $"Operation {index} reads value {operand.Id} that this program neither defines, receives, "
                        + "holds as a constant nor declares that it reaches.");

                if (operand.Addressed is { } pointed && pointed >= AddressedPositions)
                    throw new InvalidOperationException(
                        $"Operation {index} refers to position {pointed} of the run an activation points into but this "
                        + $"program declares a run of {AddressedPositions}.");
            }

            var successors = operation.Control.Successors;
            for (var position = 0; position < successors.Count; position++)
            {
                var (target, condition, _) = successors[position];
                if (target < 0 || target >= Operations.Count)
                    throw new InvalidOperationException(
                        $"Operation {index} goes to {target} but this program has no such operation.");

                if (condition is null && position != successors.Count - 1)
                    throw new InvalidOperationException(
                        $"Operation {index} has an unconditional destination before its last successor.");
            }

            if (operation.Effect is MeaningEffect.Write
                && operation.Result is { Lifetime: LifetimeClass.Constant } written)
                throw new InvalidOperationException(
                    $"Operation {index} writes value {written.Id} that is constant.");

            if (operation is { Effect: MeaningEffect.Write, Result: null } && operation.Operands.Count != 2)
                throw new InvalidOperationException(
                    $"Operation {index} has no result and writes its second operand where its first points. It needs "
                    + $"two operands but has {operation.Operands.Count}.");

            if (operation.Effect is not MeaningEffect.Invoke && operation.Callee is { } callee)
                throw new InvalidOperationException(
                    $"Operation {index} names program {callee} as its callee and does not invoke.");

            if (operation.Effect is not MeaningEffect.Invoke && operation.EnteredBy is { } naming)
                throw new InvalidOperationException(
                    $"Operation {index} names the program it enters by its operand at {naming} and does not "
                    + "invoke.");

            if (operation.Effect is MeaningEffect.Invoke
                && operation.Callee.HasValue == operation.EnteredBy.HasValue)
                throw new InvalidOperationException(
                    $"Operation {index} invokes and must give the program it enters either directly or by an operand. "
                    + "It has "
                    + (operation.Callee.HasValue ? "both." : "neither."));

            if (operation.EnteredBy is { } names && (names < 0 || names >= operation.Operands.Count))
                throw new InvalidOperationException(
                    $"Operation {index} takes the program it enters from its operand at {names} but it has "
                    + $"{operation.Operands.Count} operands.");

            if ((operation.Effect is MeaningEffect.Compare) != operation.Relation.HasValue)
                throw new InvalidOperationException(
                    operation.Relation is { } relation
                        ? $"Operation {index} has the relation {relation} and does not compare."
                        : $"Operation {index} compares and has no relation.");

            // Only a host call or a suspension has a host call name. A suspension's is the one the host resumes it
            // through.
            var stops = operation.Effect is MeaningEffect.Suspend;
            if ((operation.Effect is MeaningEffect.Cross || stops) != (operation.HostCall is not null))
                throw new InvalidOperationException(
                    operation.HostCall is { } hostCall
                        ? $"Operation {index} names the host call '{hostCall}' and neither calls the host nor "
                          + "suspends."
                        : stops
                            ? $"Operation {index} suspends and has no host call to resume through."
                            : $"Operation {index} is a host call and names none.");

            if (operation is { Effect: MeaningEffect.Raise, CanFault: false })
                throw new InvalidOperationException(
                    $"Operation {index} raises a fault and is marked as unable to fault.");

            if (operation is { CanFault: false, Handler: { } unreached })
                throw new InvalidOperationException(
                    $"Operation {index} sends its fault to operation {unreached} and cannot fault.");

            // Only an operation outside every region must send its fault to an Accept. A region waiting for a run sends
            // control to that run.
            if (operation.Handler is { } handler && (handler < 0 || handler >= Operations.Count))
                throw new InvalidOperationException(
                    $"Operation {index} sends its fault to operation {handler} but this program has no such "
                    + "operation.");

            if (operation is { EnclosingRegion: null, Handler: { } unlaid }
                && Operations[unlaid].Effect is not MeaningEffect.Accept)
                throw new InvalidOperationException(
                    $"Operation {index} is in no region and sends its fault to operation {unlaid} that does not accept "
                    + "one.");
        }

        AssertRegionsValid();
        AssertNoTempAcrossCall();
    }

    /// <summary>Returns the start of each block in order.</summary>
    public IReadOnlyList<int> Blocks()
    {
        return _blocks ??= Cut();
    }

    private int[] Cut()
    {
        if (Operations.Count == 0) return [];

        HashSet<int> starts = [0];
        for (var at = 0; at < Operations.Count; at++)
        {
            var operation = Operations[at];
            foreach (var (target, _, _) in operation.Control.Successors) starts.Add(target);

            if (operation.Control.Successors.Count > 0
                || operation.Effect is MeaningEffect.Return or MeaningEffect.Raise or MeaningEffect.Invoke
                    or MeaningEffect.Leave)
                starts.Add(at + 1);
        }

        foreach (var region in Regions)
            if (region.Filter is { } filter)
                starts.Add(filter);

        starts.Remove(Operations.Count);
        CutLongRuns(starts);

        return [.. starts.Order()];
    }

    /// <summary>Returns the number of faulting host calls from one operation up to another that is excluded.</summary>
    public int FaultingHostCalls(int from, int past)
    {
        var hostCalls = 0;
        for (var at = from; at < past; at++)
            if (Operations[at] is { Effect: MeaningEffect.Cross, CanFault: true })
                hostCalls++;

        return hostCalls;
    }

    private void CutLongRuns(HashSet<int> starts)
    {
        var hostCalls = 0;
        for (var at = 0; at < Operations.Count; at++)
        {
            if (starts.Contains(at)) hostCalls = 0;

            hostCalls += FaultingHostCalls(at, at + 1);
            if (hostCalls < FaultingHostCallsPerBlock || at + 1 >= Operations.Count) continue;

            starts.Add(at + 1);
        }
    }

    /// <summary>Returns the values that need a location in the order a placement reads them.</summary>
    public IReadOnlyList<MeaningValue> Stored()
    {
        List<MeaningValue> values = [];
        HashSet<MeaningValue> stated = [];
        foreach (var value in Parameters)
            if (value.Lifetime is not LifetimeClass.Constant && stated.Add(value))
                values.Add(value);

        foreach (var operation in Operations)
            if (operation.Result is { Lifetime: not LifetimeClass.Constant } result && stated.Add(result))
                values.Add(result);

        return values;
    }

    /// <summary>Returns each number the operations read once and in order of first read.</summary>
    public IReadOnlyList<long> Numbers()
    {
        List<long> numbers = [];
        HashSet<long> stated = [];
        foreach (var operation in Operations)
        foreach (var operand in operation.Operands)
            if (IsNumber(operand) && stated.Add(operand.Bits))
                numbers.Add(operand.Bits);

        return numbers;
    }

    /// <summary>Returns the reference of each text the operations use once and in order of first use.</summary>
    public IReadOnlyList<long> Texts()
    {
        return
        [
            .. Operations.SelectMany(operation => operation.Operands)
                .Where(operand => operand.Pooled)
                .Select(operand => operand.Bits)
                .Distinct()
        ];
    }

    public static bool IsNumber(MeaningValue value)
    {
        return value is { Lifetime: LifetimeClass.Constant, Program: null, Addressed: null, Pooled: false }
               && !value.Type.IsReference;
    }

    private void AssertRegionsValid()
    {
        for (var index = 0; index < Regions.Count; index++)
        {
            var region = Regions[index];
            if (region.Receiver < 0 || region.Receiver >= Operations.Count)
                throw new InvalidOperationException(
                    $"Region {index} resumes at operation {region.Receiver} but this program has no such operation.");

            if (region.Pending is { } owes)
            {
                if (owes < 0 || owes >= Operations.Count)
                    throw new InvalidOperationException(
                        $"Region {index} requires the run beginning at operation {owes} but this program has no such "
                        + "operation.");

                if (region.Receiver != owes)
                    throw new InvalidOperationException(
                        $"Region {index} requires the run beginning at operation {owes} and resumes at operation "
                        + $"{region.Receiver}. A walk unwinding it runs neither.");
            }
            else if (Operations[region.Receiver].Effect is not MeaningEffect.Accept)
            {
                throw new InvalidOperationException(
                    $"Region {index} surrounds the receiver at operation {region.Receiver} that does not accept a "
                    + "fault.");
            }

            var walked = new HashSet<int> { index };
            for (var outward = region.Enclosing; outward is { } enclosing; outward = Regions[enclosing].Enclosing)
            {
                if (enclosing < 0 || enclosing >= Regions.Count)
                    throw new InvalidOperationException(
                        $"Region {index} is enclosed by {enclosing} but this program has no such region.");

                if (!walked.Add(enclosing))
                    throw new InvalidOperationException(
                        $"Region {index} encloses itself. A fault walking outward from it never leaves it.");
            }
        }

        for (var index = 0; index < Operations.Count; index++)
        {
            var operation = Operations[index];
            if (operation.EnclosingRegion is { } enclosingRegion
                && (enclosingRegion < 0 || enclosingRegion >= Regions.Count))
                throw new InvalidOperationException(
                    $"Operation {index} is in region {enclosingRegion} that this program does not define.");

            if (operation.EnclosingRegion is { } region && operation.Handler is { } handler
                && Regions[region].Receiver != handler)
                throw new InvalidOperationException(
                    $"Operation {index} sends its fault to operation {handler} and is in a region whose "
                    + $"receiver is operation {Regions[region].Receiver}.");

            if ((operation.Effect is MeaningEffect.Suspend) != operation.Resumption.HasValue)
                throw new InvalidOperationException(
                    operation.Resumption is { } resumed
                        ? $"Operation {index} resumes into program {resumed} and does not suspend."
                        : $"Operation {index} suspends and has no program to resume in.");

            if (operation.Resumption is { } entered and < 0)
                throw new InvalidOperationException(
                    $"Operation {index} resumes into program {entered} but the program list has no such position.");

            if (operation.Enters is { } resumedProgram
                && (operation.Effect is not MeaningEffect.Cross || resumedProgram < 0))
                throw new InvalidOperationException(
                    operation.Effect is MeaningEffect.Cross
                        ? $"Operation {index} records entering program {resumedProgram} that is not in the program "
                          + "list."
                        : $"Operation {index} records entering program {resumedProgram} and does not call the host.");
        }
    }

    private void AssertNoTempAcrossCall()
    {
        var successors = BuildSuccessors();
        var order = ReversePostOrder(successors);
        var liveIn = new HashSet<MeaningValue>[Operations.Count];
        for (var index = 0; index < liveIn.Length; index++)
            liveIn[index] = [];

        bool changed;
        do
        {
            changed = false;
            for (var position = order.Count - 1; position >= 0; position--)
            {
                var index = order[position];
                var operation = Operations[index];
                var live = LiveOut(index, successors, liveIn);

                if (operation.Result is { } defined)
                    live.Remove(defined);

                foreach (var operand in operation.Operands)
                    live.Add(operand);

                foreach (var (_, condition, _) in operation.Control.Successors)
                    if (condition is not null)
                        live.Add(condition);

                if (live.SetEquals(liveIn[index]))
                    continue;

                liveIn[index] = live;
                changed = true;
            }
        }
        while (changed);

        foreach (var index in order)
        {
            var operation = Operations[index];
            if (operation.Effect is not MeaningEffect.Invoke && operation.Enters is null)
                continue;

            var live = LiveOut(index, successors, liveIn);
            if (operation.Result is { } returned)
                live.Remove(returned);

            foreach (var value in live)
                if (value.Lifetime is LifetimeClass.Temporary)
                    throw new InvalidOperationException(
                        $"Value {value.Id} is temporary and lives across the activation entered at operation {index} "
                        + "that writes the location holding it.");
        }
    }

    private static HashSet<MeaningValue> LiveOut(int index, List<int>[] successors, HashSet<MeaningValue>[] liveIn)
    {
        HashSet<MeaningValue> live = [];
        foreach (var successor in successors[index])
            live.UnionWith(liveIn[successor]);

        return live;
    }

    /// <summary>Returns the successors of each operation including the receiver of its fault.</summary>
    public IReadOnlyList<IReadOnlyList<int>> Following()
    {
        return BuildSuccessors();
    }

    private List<int>[] BuildSuccessors()
    {
        var successors = new List<int>[Operations.Count];
        for (var index = 0; index < Operations.Count; index++)
        {
            var operation = Operations[index];
            List<int> targets = [];
            foreach (var (target, _, _) in operation.Control.Successors)
                targets.Add(target);

            if (FallsThrough(operation) && index + 1 < Operations.Count)
                targets.Add(index + 1);

            if (operation.Handler is { } handler)
                targets.Add(handler);

            successors[index] = targets;
        }

        return successors;
    }

    private List<int> ReversePostOrder(List<int>[] successors)
    {
        List<int> order = [];
        if (successors.Length == 0)
            return order;

        var visited = new bool[successors.Length];
        var reached = new int[successors.Length];
        var walk = new Stack<int>();

        // An Accept that no faulting operation refers to has no incoming edge and is a root.
        for (var root = 0; root < successors.Length; root++)
        {
            if (visited[root] || (root != 0 && Operations[root].Effect is not MeaningEffect.Accept))
                continue;

            visited[root] = true;
            walk.Push(root);

            while (walk.Count > 0)
            {
                var index = walk.Peek();
                var targets = successors[index];
                if (reached[index] < targets.Count)
                {
                    var next = targets[reached[index]++];
                    if (!visited[next])
                    {
                        visited[next] = true;
                        walk.Push(next);
                    }

                    continue;
                }

                walk.Pop();
                order.Add(index);
            }
        }

        order.Reverse();
        return order;
    }

    private static bool FallsThrough(MeaningOp operation)
    {
        // Control does not reach the operation after a Return or a Raise.
        if (operation.Effect is MeaningEffect.Return or MeaningEffect.Raise)
            return false;

        var successors = operation.Control.Successors;
        return successors.Count == 0 || successors[^1].Condition is not null;
    }
}
