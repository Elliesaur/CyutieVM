using CyutieVM.Core.Generate.Executed;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

// For a run of operations stored as one kind, this half of `ProgramDriver` picks the values and record fields to leave
// out.
internal sealed partial class ProgramDriver
{
    private readonly Dictionary<int, MeaningValue> _produced = [];
    private ExecutedFlow? _flow;
    private int _step;

    private static ExecutedFlow Flowed(MeaningProgram program, int at, int count, bool forwarding)
    {
        var offsets = new int[count + 1];
        for (var step = 0; step < count; step++) offsets[step + 1] = offsets[step] + ExecutedRecords.Length(program, at + step);

        Dictionary<(int Step, int Value), int> forwards = [];
        for (var step = 1; step < count && forwarding; step++)
        {
            var operation = program.Operations[at + step];
            foreach (var (value, read) in Reads(operation))
            {
                if (value < operation.Operands.Count && !Consumes(operation)) continue;

                var producer = Producer(program, at, step, read);
                if (producer >= 0) forwards[(step, value)] = producer;
            }
        }

        HashSet<int> skipped = [];
        for (var step = 0; step + 1 < count; step++)
        {
            var result = program.Operations[at + step].Result;
            if (result is null || !forwards.ContainsValue(step) || !Unread(program, at, step, count, forwards)) continue;

            skipped.Add(step);
        }

        HashSet<int> left = [];
        for (var step = 1; step < count; step++) left.Add(offsets[step] + ExecutedRecords.Head);

        foreach (var ((step, value), _) in forwards)
        {
            left.Add(offsets[step] + ExecutedRecords.ClassOf(value));
            left.Add(offsets[step] + ExecutedRecords.WordOf(value));
        }

        foreach (var step in skipped)
        {
            var result = ExecutedRecords.ResultValue(program.Operations[at + step]);
            left.Add(offsets[step] + ExecutedRecords.ClassOf(result));
            left.Add(offsets[step] + ExecutedRecords.WordOf(result));
        }

        return new ExecutedFlow(forwards, skipped, left, offsets[count]);
    }

    private static IEnumerable<(int Value, MeaningValue Read)> Reads(MeaningOp operation)
    {
        for (var operand = 0; operand < operation.Operands.Count; operand++)
            yield return (operand, operation.Operands[operand]);

        var condition = 0;
        foreach (var (_, held, _) in operation.Control.Successors)
            if (held is not null)
                yield return (ExecutedRecords.ConditionValue(operation, condition++), held);
    }

    private static int Producer(MeaningProgram program, int at, int step, MeaningValue read)
    {
        if (read.Lifetime is not LifetimeClass.Temporary || program.Reaches.Contains(read)) return -1;

        for (var earlier = step - 1; earlier >= 0; earlier--)
        {
            var operation = program.Operations[at + earlier];
            if (!ReferenceEquals(operation.Result, read)) continue;

            return Produces(operation) ? earlier : -1;
        }

        return -1;
    }

    private static bool Unread(
        MeaningProgram program,
        int at,
        int step,
        int count,
        IReadOnlyDictionary<(int Step, int Value), int> forwards)
    {
        var result = program.Operations[at + step].Result;
        if (ReferenceEquals(program.Result, result)) return false;

        for (var index = 0; index < program.Operations.Count; index++)
            foreach (var (value, read) in Reads(program.Operations[index]))
            {
                if (!ReferenceEquals(read, result)) continue;

                var inside = index - at;
                if (inside <= step || inside >= count || !forwards.TryGetValue((inside, value), out var source) || source != step)
                    return false;
            }

        return true;
    }

    private static bool Produces(MeaningOp operation)
    {
        return operation.Result is not null
               && operation.Effect is MeaningEffect.Add or MeaningEffect.Subtract or MeaningEffect.Multiply
                   or MeaningEffect.Divide or MeaningEffect.Remainder or MeaningEffect.And or MeaningEffect.Or
                   or MeaningEffect.Xor or MeaningEffect.Complement or MeaningEffect.ShiftLeft
                   or MeaningEffect.ShiftRight or MeaningEffect.Select or MeaningEffect.Convert
                   or MeaningEffect.Compare or MeaningEffect.Read;
    }

    private static bool Consumes(MeaningOp operation)
    {
        return Produces(operation) || operation.Effect is MeaningEffect.Write;
    }

    private bool Roomy()
    {
        if (_execution.Widest is not { } widest) return true;

        var plain = _kinds.Values.Count(kind => !kind.Flow.Forwarding);
        var forwarding = _kinds.Values.Where(kind => kind.Flow.Forwarding).Sum(kind => kind.Bodies.Count);

        return (Math.Max(_planned, plain) * _execution.Bodies) + forwarding + _execution.Bodies <= widest;
    }

    private MeaningValue? Forwarded(int value)
    {
        if (_flow is not { } flow || !flow.Forwards.TryGetValue((_step, value), out var source)) return null;

        return _produced.TryGetValue(source, out var word)
            ? word
            : throw new EmissionException($"Step {_step} takes the value of step {source} and that step stored none.");
    }

    private bool ToHost(MeaningValue word)
    {
        if (_flow is not { } flow) return false;

        if (flow.Forwards.Values.Contains(_step))
            _produced[_step] = word.Type.Equals(WordMasks.Word)
                ? word
                : _build.Target.Compute(MeaningEffect.Convert, WordMasks.Word, [word]);

        return flow.Skipped.Contains(_step);
    }
}
