using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>
/// Computes what one emitted program returns for the values it receives and the locations it reaches.
/// </summary>
internal static class EmittedArithmetic
{
    private static readonly IReadOnlyDictionary<MeaningValue, ulong> EmptyValues =
        new Dictionary<MeaningValue, ulong>();

    private static ulong Compute(
        MeaningProgram program,
        IReadOnlyList<ulong> received,
        IReadOnlyDictionary<MeaningValue, ulong> reaches,
        IReadOnlyDictionary<int, MeaningProgram> follows,
        HashSet<int> following,
        ulong? current)
    {
        if (received.Count != program.Parameters.Count)
            throw new EmissionException(
                $"This program receives {program.Parameters.Count} values and {received.Count} were given.");

        Dictionary<MeaningValue, ulong> words = new(reaches);
        for (var at = 0; at < received.Count; at++)
            words[program.Parameters[at]] = received[at];

        for (var at = 0; at < program.Operations.Count; at++)
        {
            var operation = program.Operations[at];
            if (operation.Control.Successors.Count > 0)
                throw new EmissionException(
                    $"Operation {at} redirects control and no value computation does that.");

            if (operation.Effect is MeaningEffect.Return)
                return operation.Operands.Count == 1
                    ? WordOf(words, operation.Operands[0])
                    : throw new EmissionException($"Operation {at} returns no value and cannot declare one.");

            if (operation.Result is not { } result)
                throw new EmissionException($"Operation {at} defines no value and nothing reads what it did.");

            words[result] = operation.Effect switch
            {
                MeaningEffect.Read => Read(words, operation, at, current),
                MeaningEffect.Invoke => Invoked(words, operation, at, follows, following, current),
                _ => Computed(words, operation, at)
            };
        }

        throw new EmissionException("This program declares no result and nothing reads what it computes.");
    }

    private static ulong Read(
        IReadOnlyDictionary<MeaningValue, ulong> words, MeaningOp operation, int at, ulong? current)
    {
        if (operation.Operands.Count != 1)
            throw new EmissionException(
                $"Operation {at} reads one position of a run but no value computation addresses one.");

        if (current is { } word && !words.ContainsKey(operation.Operands[0])) return word;

        return WordOf(words, operation.Operands[0]);
    }

    private static ulong Invoked(
        IReadOnlyDictionary<MeaningValue, ulong> words,
        MeaningOp operation,
        int at,
        IReadOnlyDictionary<int, MeaningProgram> follows,
        HashSet<int> following,
        ulong? current)
    {
        if (operation.Callee is not { } callee || !follows.TryGetValue(callee, out var called))
            throw new EmissionException(
                $"Operation {at} invokes a routine this evaluation was not given and nothing declares what it "
                + "returns.");

        if (!following.Add(callee))
            throw new EmissionException(
                $"Operation {at} invokes a routine already being followed and no value computation recurs.");

        List<ulong> stated = [];
        foreach (var operand in operation.Operands) stated.Add(WordOf(words, operand));

        var result = Compute(called, stated, EmptyValues, follows, following, current);
        following.Remove(callee);

        return result;
    }

    internal static ulong Computed(IReadOnlyDictionary<MeaningValue, ulong> words, MeaningOp operation, int at)
    {
        if (operation.Operands.Count is 0)
            throw new EmissionException($"Operation {at} reads nothing and computes nothing.");

        var left = WordOf(words, operation.Operands[0]);
        if (operation.Effect is MeaningEffect.Complement) return ~left;
        if (operation is { Effect: MeaningEffect.Convert, Result.Type.Bits: 64 }) return left;

        if (operation.Operands.Count != 2)
            throw new EmissionException(
                $"Operation {at} declares {operation.Operands.Count} operands but this effect reads two.");

        var right = WordOf(words, operation.Operands[1]);

        return operation.Effect switch
        {
            MeaningEffect.Add => unchecked(left + right),
            MeaningEffect.Subtract => unchecked(left - right),
            MeaningEffect.Multiply => unchecked(left * right),
            MeaningEffect.And => left & right,
            MeaningEffect.Or => left | right,
            MeaningEffect.Xor => left ^ right,
            MeaningEffect.Divide when !operation.ReadsSigned => left / right,
            MeaningEffect.Compare when !operation.ReadsSigned => Relates(operation.Relation, left, right) ? 1UL : 0UL,

            MeaningEffect.ShiftLeft => left << (int)(right & 63),
            MeaningEffect.ShiftRight => operation.ReadsSigned
                ? unchecked((ulong)((long)left >> (int)(right & 63)))
                : left >> (int)(right & 63),
            _ => throw new EmissionException(
                $"Operation {at} computes with {operation.Effect} that no value computation names.")
        };
    }

    private static bool Relates(MeaningRelation? relation, ulong left, ulong right)
    {
        return relation switch
        {
            MeaningRelation.Equal => left == right,
            MeaningRelation.NotEqual => left != right,
            MeaningRelation.Less => left < right,
            MeaningRelation.LessOrEqual => left <= right,
            MeaningRelation.Greater => left > right,
            MeaningRelation.GreaterOrEqual => left >= right,
            _ => throw new EmissionException("A comparison has no relation.")
        };
    }

    private static ulong WordOf(IReadOnlyDictionary<MeaningValue, ulong> words, MeaningValue value)
    {
        if (value.Lifetime is LifetimeClass.Constant) return unchecked((ulong)value.Bits);

        return words.TryGetValue(value, out var word)
            ? word
            : throw new EmissionException($"Value {value.Id} contains nothing this evaluation was given.");
    }
}
