using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Requirements;

/// <summary>Decides whether a build's heap is static or collected.</summary>
internal sealed class HeapDemand
{
    private const int Budget = 4096;

    private const long Probe = 0x3D61_B7C2_95E8_0A4F;

    private readonly IReadOnlyList<MeaningProgram> _programs;
    private readonly Dictionary<int, MeaningProgram> _byId = [];
    private readonly long _cursorAt;

    private HeapDemand(IReadOnlyList<MeaningProgram> programs, long cursorAt)
    {
        _programs = programs;
        _cursorAt = cursorAt;
        foreach (var program in programs) _byId[program.Id] = program;
    }

    public bool Collects { get; private set; }

    public long UsedPositions { get; private set; }

    public static HeapDemand Of(IReadOnlyList<MeaningProgram> programs, int? start, long cursorAt, long holds)
    {
        var demand = new HeapDemand(programs, cursorAt);
        demand.Decide(start, holds);

        return demand;
    }

    private void Decide(int? start, long holds)
    {
        Dictionary<int, long> sizes = [];
        HashSet<int> hostCall = [];
        foreach (var program in _programs)
        {
            if (Allocated(program, hostCall) is { } size && size > 0) sizes[program.Id] = size;
        }

        // A program that takes from the shared heap may run at the same time as other entries.
        if (hostCall.Count > 0) Collects = true;

        var allocating = sizes.Keys.Concat(hostCall).ToHashSet();
        if (allocating.Count == 0 && !Collects) return;

        // A library's exports may be called without end.
        if (start is null) Collects = true;

        var reaching = Reaching(allocating);
        Loops(reaching, allocating);
        Recursions(reaching);
        var roots = Roots(start);
        var once = Reachable(roots);
        foreach (var program in _programs)
        {
            if (!reaching.Contains(program.Id)) continue;

            // An entry other than the start program may run any number of times.
            if (!once.Contains(program.Id) || (program.IsEntry && program.Id != start && !program.IsTypeInitializer))
                Collects = true;
        }

        UsedPositions = Once(once, sizes);

        // The runs every path from the start takes must fit the static heap.
        if (!Collects && Total(roots, reaching, sizes) > holds) Collects = true;
    }

    private long? Allocated(MeaningProgram program, HashSet<int> hostCall)
    {
        Dictionary<int, int> defined = [];
        Dictionary<int, int> definitions = [];
        for (var at = 0; at < program.Operations.Count; at++)
        {
            var operation = program.Operations[at];
            if (string.Equals(operation.HostCall, EngineHostCalls.HeapTake, StringComparison.Ordinal))
                hostCall.Add(program.Id);

            if (operation.Result is not { } result) continue;

            definitions[result.Id] = definitions.GetValueOrDefault(result.Id) + 1;
            if (operation.Effect is not MeaningEffect.Write) defined[result.Id] = at;
        }

        Dictionary<int, long> taken = [];
        for (var at = 0; at < program.Operations.Count; at++)
            if (ReadsCursor(program.Operations[at]))
                taken[at] = -1;

        var known = true;
        foreach (var operation in program.Operations)
        {
            if (!WritesCursor(operation)) continue;

            if (MovedOn(program, operation.Operands[1], defined, definitions) is { } moved
                && taken.ContainsKey(moved.Read))
                taken[moved.Read] = Math.Max(taken[moved.Read], moved.By);
            else
                known = false;
        }

        foreach (var (_, size) in taken)
            if (size < 0)
                known = false;

        if (!known)
        {
            Collects = true;

            return null;
        }

        long total = 0;
        foreach (var (_, size) in taken) total = SaturatingSum(total, size);

        return total;
    }

    private (int Read, long By)? MovedOn(
        MeaningProgram program,
        MeaningValue value,
        IReadOnlyDictionary<int, int> defined,
        IReadOnlyDictionary<int, int> definitions)
    {
        int? read = null;
        var budget = Budget;
        if (Evaluated(program, value, defined, definitions, 0, ref read, ref budget) is not { } low
            || read is not { } at)
            return null;

        int? again = null;
        budget = Budget;
        if (Evaluated(program, value, defined, definitions, Probe, ref again, ref budget) is not { } high
            || again != at
            || unchecked(high - Probe) != low)
            return null;

        return (at, low);
    }

    private long? Evaluated(
        MeaningProgram program,
        MeaningValue value,
        IReadOnlyDictionary<int, int> defined,
        IReadOnlyDictionary<int, int> definitions,
        long cursor,
        ref int? read,
        ref int budget)
    {
        if (--budget < 0) return null;

        if (value.Lifetime is LifetimeClass.Constant)
            return value is { Program: null, Pooled: false, Addressed: null } ? value.Bits : null;

        if (!defined.TryGetValue(value.Id, out var at) || definitions[value.Id] != 1) return null;

        var operation = program.Operations[at];
        if (ReadsCursor(operation))
        {
            if (read is { } earlier && earlier != at) return null;

            read = at;

            return cursor;
        }

        var operands = operation.Operands;
        if (operands.Count is < 1 or > 2) return null;
        if (Evaluated(program, operands[0], defined, definitions, cursor, ref read, ref budget) is not { } left)
            return null;

        if (operands.Count == 1)
            return operation.Effect is MeaningEffect.Complement ? ~left : null;

        if (Evaluated(program, operands[1], defined, definitions, cursor, ref read, ref budget) is not { } right)
            return null;

        return operation.Effect switch
        {
            MeaningEffect.Add => unchecked(left + right),
            MeaningEffect.Subtract => unchecked(left - right),
            MeaningEffect.Multiply => unchecked(left * right),
            MeaningEffect.And => left & right,
            MeaningEffect.Or => left | right,
            MeaningEffect.Xor => left ^ right,
            MeaningEffect.ShiftLeft => left << (int)(right & 63),
            MeaningEffect.ShiftRight when operation.ReadsSigned => left >> (int)(right & 63),
            MeaningEffect.ShiftRight => (long)((ulong)left >> (int)(right & 63)),
            _ => null
        };
    }

    private bool ReadsCursor(MeaningOp operation)
    {
        return operation.Effect is MeaningEffect.Read
               && operation.Operands.Count == 1
               && operation.Operands[0] is { Lifetime: LifetimeClass.Constant } at
               && at.Bits == _cursorAt;
    }

    private bool WritesCursor(MeaningOp operation)
    {
        return operation.Effect is MeaningEffect.Write
               && operation.Result is null
               && operation.Operands.Count == 2
               && operation.Operands[0] is { Lifetime: LifetimeClass.Constant } at
               && at.Bits == _cursorAt;
    }

    private HashSet<int> Reaching(HashSet<int> allocating)
    {
        HashSet<int> reaching = [.. allocating];
        var moved = true;
        while (moved)
        {
            moved = false;
            foreach (var program in _programs)
            {
                if (reaching.Contains(program.Id)) continue;

                foreach (var operation in program.Operations)
                {
                    if (!Calls(operation, out var callee)) continue;
                    if (callee is { } named && !reaching.Contains(named)) continue;

                    reaching.Add(program.Id);
                    moved = true;

                    break;
                }
            }
        }

        return reaching;
    }

    private void Loops(HashSet<int> reaching, HashSet<int> allocating)
    {
        foreach (var program in _programs)
        {
            if (!reaching.Contains(program.Id)) continue;

            var cyclic = Cyclic(program);
            for (var at = 0; at < program.Operations.Count; at++)
            {
                var operation = program.Operations[at];
                // The compile cannot count the runs of a callee resolved at run time or of an allocating callee inside
                // a loop.
                if (Calls(operation, out var callee))
                {
                    if (callee is null || (cyclic[at] && reaching.Contains(callee.Value))) Collects = true;

                    continue;
                }

                if (cyclic[at] && allocating.Contains(program.Id) && Allocates(operation)) Collects = true;
            }
        }
    }

    private void Recursions(HashSet<int> reaching)
    {
        foreach (var program in _programs)
        {
            if (!reaching.Contains(program.Id)) continue;

            if (Reachable(Callees(program)).Contains(program.Id)) Collects = true;
        }
    }

    private bool Allocates(MeaningOp operation)
    {
        return ReadsCursor(operation)
               || string.Equals(operation.HostCall, EngineHostCalls.HeapTake, StringComparison.Ordinal);
    }

    private static bool Calls(MeaningOp operation, out int? callee)
    {
        callee = operation.Callee;

        return operation.Effect is MeaningEffect.Invoke;
    }

    private static IEnumerable<int> Callees(MeaningProgram program)
    {
        foreach (var operation in program.Operations)
            if (Calls(operation, out var callee) && callee is { } named)
                yield return named;
    }

    private List<int> Roots(int? start)
    {
        List<int> roots = [];
        if (start is { } started) roots.Add(started);

        foreach (var program in _programs)
            if (program.IsTypeInitializer && !roots.Contains(program.Id))
                roots.Add(program.Id);

        return roots;
    }

    private HashSet<int> Reachable(IEnumerable<int> from)
    {
        HashSet<int> seen = [];
        Stack<int> pending = new(from);
        while (pending.Count > 0)
        {
            var at = pending.Pop();
            if (!seen.Add(at) || !_byId.TryGetValue(at, out var program)) continue;

            foreach (var callee in Callees(program)) pending.Push(callee);
        }

        return seen;
    }

    private static long Once(IEnumerable<int> reached, IReadOnlyDictionary<int, long> sizes)
    {
        long taken = 0;
        foreach (var at in reached) taken = SaturatingSum(taken, sizes.GetValueOrDefault(at));

        return taken;
    }

    private long Total(IReadOnlyList<int> roots, HashSet<int> reaching, IReadOnlyDictionary<int, long> sizes)
    {
        Dictionary<int, long> runs = [];
        foreach (var root in roots)
            if (reaching.Contains(root))
                runs[root] = SaturatingSum(runs.GetValueOrDefault(root), 1);

        long total = 0;
        foreach (var at in Ordered(roots, reaching))
        {
            var count = runs.GetValueOrDefault(at);
            if (count == 0 || !_byId.TryGetValue(at, out var program)) continue;

            total = SaturatingSum(total, Multiplied(count, sizes.GetValueOrDefault(at)));
            foreach (var callee in Callees(program))
                if (reaching.Contains(callee))
                    runs[callee] = SaturatingSum(runs.GetValueOrDefault(callee), count);
        }

        return total;
    }

    private List<int> Ordered(IReadOnlyList<int> roots, HashSet<int> reaching)
    {
        List<int> finished = [];
        HashSet<int> seen = [];

        void Visit(int at)
        {
            if (!reaching.Contains(at) || !seen.Add(at) || !_byId.TryGetValue(at, out var program)) return;

            foreach (var callee in Callees(program)) Visit(callee);
            finished.Add(at);
        }

        foreach (var root in roots) Visit(root);
        finished.Reverse();

        return finished;
    }

    private static bool[] Cyclic(MeaningProgram program)
    {
        var count = program.Operations.Count;
        var successors = new List<int>[count];
        for (var at = 0; at < count; at++)
        {
            var operation = program.Operations[at];
            List<int> next = [];
            var unconditional = false;
            foreach (var (target, condition, _) in operation.Control.Successors)
            {
                next.Add(target);
                unconditional |= condition is null;
            }

            if (!unconditional && operation.Effect is not (MeaningEffect.Return or MeaningEffect.Raise) && at + 1 < count)
                next.Add(at + 1);

            if (operation.Handler is { } handler) next.Add(handler);

            successors[at] = next;
        }

        var cyclic = new bool[count];
        foreach (var component in Components(successors))
        {
            if (component.Count > 1)
            {
                foreach (var at in component) cyclic[at] = true;

                continue;
            }

            var only = component[0];
            if (successors[only].Contains(only)) cyclic[only] = true;
        }

        return cyclic;
    }

    private static List<List<int>> Components(List<int>[] successors)
    {
        var count = successors.Length;
        var index = new int[count];
        var low = new int[count];
        var onStack = new bool[count];
        Array.Fill(index, -1);
        Stack<int> stack = new();
        List<List<int>> components = [];
        var next = 0;

        for (var root = 0; root < count; root++)
        {
            if (index[root] >= 0) continue;

            Stack<(int Node, int Edge)> walk = new();
            walk.Push((root, 0));
            index[root] = low[root] = next++;
            stack.Push(root);
            onStack[root] = true;

            while (walk.Count > 0)
            {
                var (node, edge) = walk.Pop();
                if (edge < successors[node].Count)
                {
                    walk.Push((node, edge + 1));
                    var to = successors[node][edge];
                    if (to < 0 || to >= count) continue;

                    if (index[to] < 0)
                    {
                        index[to] = low[to] = next++;
                        stack.Push(to);
                        onStack[to] = true;
                        walk.Push((to, 0));
                    }
                    else if (onStack[to])
                    {
                        low[node] = Math.Min(low[node], index[to]);
                    }

                    continue;
                }

                if (walk.Count > 0)
                {
                    var parent = walk.Peek().Node;
                    low[parent] = Math.Min(low[parent], low[node]);
                }

                if (low[node] != index[node]) continue;

                List<int> component = [];
                int member;
                do
                {
                    member = stack.Pop();
                    onStack[member] = false;
                    component.Add(member);
                } while (member != node);

                components.Add(component);
            }
        }

        return components;
    }

    private static long SaturatingSum(long left, long right)
    {
        if (right < 0) return long.MaxValue;

        return left > long.MaxValue - right ? long.MaxValue : left + right;
    }

    private static long Multiplied(long left, long right)
    {
        if (left == 0 || right == 0) return 0;

        return left > long.MaxValue / right ? long.MaxValue : left * right;
    }
}
