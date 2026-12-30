using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>
///     Chooses which temporaries of a program are pushed where they are created and read back from the top.
/// </summary>
internal sealed class OperandStackPlan
{
    private const long Bottom = 4096;

    private static readonly HashSet<MeaningEffect> Pure =
    [
        MeaningEffect.Add, MeaningEffect.Subtract, MeaningEffect.Multiply, MeaningEffect.And, MeaningEffect.Or,
        MeaningEffect.Xor, MeaningEffect.Complement, MeaningEffect.ShiftLeft, MeaningEffect.ShiftRight,
        MeaningEffect.Select, MeaningEffect.Convert, MeaningEffect.Compare, MeaningEffect.Read
    ];

    private readonly Dictionary<int, OperandStackStep> _steps;

    private OperandStackPlan(
        Dictionary<int, OperandStackStep> steps, int height, int pushed, int copies, int swaps)
    {
        _steps = steps;
        Height = height;
        Pushed = pushed;
        Copies = copies;
        Swaps = swaps;
    }

    /// <summary>Gets the most entries the run contains at once.</summary>
    public int Height { get; }

    public int Pushed { get; }

    /// <summary>Gets how many values are copied by a dup before their second read.</summary>
    public int Copies { get; }

    /// <summary>Gets how many operations exchange the top two entries before they read.</summary>
    public int Swaps { get; }

    /// <summary>Gets the values the plan pushes. The frame has no position for them.</summary>
    public IReadOnlySet<MeaningValue> Values { get; private init; } = new HashSet<MeaningValue>();

    /// <summary>
    ///     Returns what the operation at a position does on the run or <see langword="null" /> if it does nothing.
    /// </summary>
    public OperandStackStep? StepAt(int position)
    {
        return _steps.GetValueOrDefault(position);
    }

    /// <summary>Plans the pushes of a program. Returns <see langword="null" /> if no value can be pushed.</summary>
    public static OperandStackPlan? Of(
        MeaningProgram program, IEnumerable<int> blocks, int height, bool copies, bool swaps)
    {
        var starts = Starts(program, blocks);
        var chosen = Chosen(program, starts, copies, out var uses);
        Dictionary<int, OperandStackStep> steps = [];
        while (chosen.Count > 0)
        {
            var refused = Simulate(program, starts, chosen, uses, height, copies, swaps, steps, out var highest);
            if (refused.Count > 0)
            {
                chosen.ExceptWith(refused);

                continue;
            }

            var plan = new OperandStackPlan(
                steps,
                highest,
                steps.Values.Count(step => step.Pushes is not null),
                steps.Values.Count(step => step.CopyOf is not null),
                steps.Values.Count(step => step.SwapOf is not null))
            {
                Values = steps.Values.Where(step => step.Pushes is not null).Select(step => step.Pushes!).ToHashSet()
            };

            plan.Prove(program, starts);

            return plan.Pushed == 0 ? null : plan;
        }

        return null;
    }

    /// <summary>Determines whether an operation runs while the run contains an entry.</summary>
    public static bool IsPure(MeaningOp operation)
    {
        return Pure.Contains(operation.Effect)
               && !operation.CanFault
               && !operation.Filtering
               && operation.Handler is null
               && operation.Resumption is null
               && operation.Enters is null;
    }

    /// <summary>Runs the plan with a number in place of each value and checks every read.</summary>
    public void Prove(MeaningProgram program, IReadOnlyCollection<int> blocks)
    {
        var starts = Starts(program, blocks);
        Dictionary<MeaningValue, long> numbers = [];
        foreach (var operation in program.Operations)
            if (operation.Result is { } result)
                numbers.TryAdd(result, numbers.Count + 1);

        Dictionary<long, long> run = [];
        long count = 0;
        for (var position = 0; position < program.Operations.Count; position++)
        {
            var operation = program.Operations[position];
            if (Array.BinarySearch(starts, position) >= 0 && count != 0)
                throw new InvalidOperationException(
                    $"Program {program.Id} holds {count} pushed entries as a block begins at {position}.");

            if (count > 0 && !IsPure(operation))
                throw new InvalidOperationException(
                    $"Program {program.Id} runs operation {position} while {count} entries are pushed.");

            if (!_steps.TryGetValue(position, out var step)) continue;

            if (step.SwapOf is { } newest)
            {
                if (count < 2 || count - 1 != newest)
                    throw new InvalidOperationException(
                        $"Program {program.Id} swaps slot {newest} at operation {position} and the newest is "
                        + $"{count - 1}.");

                (run[Bottom + count], run[Bottom + count - 1]) = (run[Bottom + count - 1], run[Bottom + count]);
            }

            if (step.CopyOf is { } source)
            {
                if (count - 1 != source)
                    throw new InvalidOperationException(
                        $"Program {program.Id} copies slot {source} at operation {position} and the newest is "
                        + $"{count - 1}.");

                count++;
                run[Bottom + count] = run[Bottom + count - 1];
            }

            foreach (var (value, (slot, depth)) in step.Reads)
            {
                var index = Bottom + count - depth;
                if (index != Bottom + slot + 1
                    || !run.TryGetValue(index, out var found)
                    || found != numbers[value])
                    throw new InvalidOperationException(
                        $"Program {program.Id} reads value {value.Id} at slot {slot} depth {depth} at operation "
                        + $"{position} and finds another.");
            }

            count -= step.Drops;
            if (count < 0)
                throw new InvalidOperationException(
                    $"Program {program.Id} drops below the bottom of the run at operation {position}.");

            if (step.Pushes is not { } pushed) continue;

            if (count != step.PushSlot)
                throw new InvalidOperationException(
                    $"Program {program.Id} pushes into slot {step.PushSlot} at operation {position} with {count} "
                    + "entries below.");

            count++;
            run[Bottom + count] = numbers[pushed];
        }

        if (count == 0) return;

        throw new InvalidOperationException($"Program {program.Id} ends with {count} pushed entries.");
    }

    private static int[] Starts(MeaningProgram program, IEnumerable<int> blocks)
    {
        SortedSet<int> starts = [.. blocks];
        foreach (var operation in program.Operations)
            if (operation.Handler is { } handler)
                starts.Add(handler);

        return [.. starts];
    }

    private static HashSet<MeaningValue> Chosen(
        MeaningProgram program, int[] starts, bool copies, out Dictionary<MeaningValue, int> uses)
    {
        HashSet<MeaningValue> barred = [.. program.Parameters, .. program.Reaches];
        if (program.Result is { } returned) barred.Add(returned);

        Dictionary<MeaningValue, int> defined = [];
        Dictionary<MeaningValue, int> madeAt = [];
        Dictionary<MeaningValue, List<int>> usedAt = [];
        for (var position = 0; position < program.Operations.Count; position++)
        {
            var operation = program.Operations[position];
            if (operation.Result is { } result)
            {
                defined[result] = defined.GetValueOrDefault(result) + 1;
                madeAt[result] = position;
            }

            foreach (var operand in operation.Operands)
            {
                if (!usedAt.TryGetValue(operand, out var positions)) usedAt[operand] = positions = [];
                if (!positions.Contains(position)) positions.Add(position);
            }

            foreach (var (_, condition, _) in operation.Control.Successors)
                if (condition is not null)
                    barred.Add(condition);
        }

        uses = [];
        HashSet<MeaningValue> chosen = [];
        foreach (var (value, positions) in usedAt)
        {
            if (value.Lifetime is not LifetimeClass.Temporary || barred.Contains(value)) continue;
            if (defined.GetValueOrDefault(value) != 1) continue;
            if (positions.Count > (copies ? 2 : 1)) continue;

            var made = madeAt[value];
            if (!IsPure(program.Operations[made])) continue;
            if (!positions.All(use => use > made && IsPure(program.Operations[use]) && BlockOf(starts, use) == BlockOf(starts, made)))
                continue;

            uses[value] = positions.Count;
            chosen.Add(value);
        }

        return chosen;
    }

    private static int BlockOf(int[] starts, int position)
    {
        var at = Array.BinarySearch(starts, position);

        return at >= 0 ? at : ~at - 1;
    }

    private static HashSet<MeaningValue> Simulate(
        MeaningProgram program,
        int[] starts,
        HashSet<MeaningValue> chosen,
        Dictionary<MeaningValue, int> uses,
        int height,
        bool copies,
        bool swaps,
        Dictionary<int, OperandStackStep> steps,
        out int highest)
    {
        HashSet<MeaningValue> refused = [];
        HashSet<MeaningValue> live = [.. chosen];
        List<Entry> stack = [];
        highest = 0;
        steps.Clear();

        void Refuse(IEnumerable<Entry> entries)
        {
            foreach (var entry in entries.ToList())
            {
                refused.Add(entry.Value);
                live.Remove(entry.Value);
                stack.Remove(entry);
            }
        }

        for (var position = 0; position < program.Operations.Count; position++)
        {
            var operation = program.Operations[position];
            if (Array.BinarySearch(starts, position) >= 0) Refuse(stack);

            List<Entry> taking = [];
            foreach (var operand in operation.Operands)
            {
                if (!live.Contains(operand)) continue;

                var entry = stack.Find(held => held.Value == operand);
                if (entry is null)
                    refused.Add(operand);
                else if (!taking.Contains(entry))
                    taking.Add(entry);
            }

            if (stack.Count > 0 && !IsPure(operation))
            {
                Refuse(stack);

                continue;
            }

            Dictionary<MeaningValue, (int Slot, int Depth)> reads = [];
            var drops = 0;
            int? copyOf = null;
            int? swapOf = null;
            if (taking.Count > 0)
            {
                var staying = taking.Where(entry => entry.Remaining > 1).ToList();
                var low = stack.Count - taking.Count;
                if (staying.Count > 0)
                {
                    if (!copies || taking.Count != 1 || stack[^1] != taking[0] || stack.Count >= height)
                    {
                        Refuse(taking);

                        continue;
                    }

                    var original = taking[0];
                    copyOf = stack.Count - 1;
                    highest = Math.Max(highest, stack.Count + 1);
                    reads[original.Value] = (stack.Count, 0);
                    original.Remaining--;
                    drops = 1;
                }
                else if (!Newest(stack, taking, low, swaps, out var swapped))
                {
                    Refuse(taking);

                    continue;
                }
                else
                {
                    if (swapped) swapOf = stack.Count - 1;

                    foreach (var entry in taking)
                        reads[entry.Value] = (stack.IndexOf(entry), stack.Count - 1 - stack.IndexOf(entry));

                    stack.RemoveRange(low, taking.Count);
                    drops = taking.Count;
                }
            }

            MeaningValue? pushes = null;
            var slot = stack.Count;
            if (operation.Result is { } result && live.Contains(result))
            {
                if (stack.Count >= height)
                {
                    refused.Add(result);
                    live.Remove(result);
                }
                else
                {
                    stack.Add(new Entry(result, uses[result]));
                    pushes = result;
                    highest = Math.Max(highest, stack.Count);
                }
            }

            if (reads.Count > 0 || pushes is not null)
                steps[position] = new OperandStackStep
                {
                    Reads = reads,
                    Drops = drops,
                    CopyOf = copyOf,
                    SwapOf = swapOf,
                    Pushes = pushes,
                    PushSlot = slot
                };
        }

        Refuse(stack);

        return refused;
    }

    private static bool Newest(List<Entry> stack, List<Entry> taking, int low, bool swaps, out bool swapped)
    {
        swapped = false;
        if (taking.All(entry => stack.IndexOf(entry) >= low)) return true;

        if (!swaps || taking.Count != 1 || stack.Count < 2 || stack[^2] != taking[0]) return false;

        (stack[^1], stack[^2]) = (stack[^2], stack[^1]);
        swapped = true;

        return true;
    }

    private sealed class Entry
    {
        public Entry(MeaningValue value, int remaining)
        {
            Value = value;
            Remaining = remaining;
        }

        public MeaningValue Value { get; }

        public int Remaining { get; set; }
    }
}
