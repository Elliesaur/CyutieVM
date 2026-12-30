using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Program;

/// <summary>Follows an emitted dispatch over the values it receives and returns the value it produces.</summary>
internal static class DispatchFollower
{
    public static ulong GetResult(
        MeaningProgram program, IReadOnlyList<ulong> received, IReadOnlyDictionary<int, MeaningProgram> follows)
    {
        return Follow(program, received, follows, [], null)
               ?? throw new EmissionException("This routine rejects where it was expected to return a value.");
    }

    /// <summary>Determines whether a routine rejects its values before it invokes anything.</summary>
    public static bool Refuses(
        MeaningProgram program, IReadOnlyList<ulong> received, IReadOnlyDictionary<int, MeaningProgram> follows)
    {
        return Follow(program, received, follows, [], null) is null;
    }

    private static ulong? Follow(
        MeaningProgram program,
        IReadOnlyList<ulong> received,
        IReadOnlyDictionary<int, MeaningProgram> follows,
        HashSet<int> following,
        ICollection<(int Callee, IReadOnlyList<ulong> Words)>? invoked)
    {
        if (received.Count != program.Parameters.Count)
            throw new EmissionException(
                $"This routine receives {program.Parameters.Count} values and {received.Count} were given.");

        Dictionary<MeaningValue, ulong> words = [];
        for (var at = 0; at < received.Count; at++) words[program.Parameters[at]] = received[at];

        var position = 0;
        for (var steps = 0; steps <= program.Operations.Count; steps++)
        {
            if (position >= program.Operations.Count)
                throw new EmissionException("Control runs off the end of this routine and it returns nothing.");

            var operation = program.Operations[position];
            switch (operation.Effect)
            {
                case MeaningEffect.Return:
                    return operation.Operands.Count == 1
                        ? WordOf(words, operation.Operands[0])
                        : throw new EmissionException($"Operation {position} returns no value.");

                case MeaningEffect.Raise:
                    return null;

                case MeaningEffect.Compare:
                    words[Defined(operation, position)] = Compared(words, operation, position) ? 1UL : 0UL;

                    break;

                case MeaningEffect.Invoke:
                    if (Invoked(words, operation, position, follows, following, invoked) is not { } returned)
                        return null;

                    words[Defined(operation, position)] = returned;

                    break;

                case MeaningEffect.Convert:
                    if (operation.Operands.Count != 1)
                        throw new EmissionException($"Operation {position} converts {operation.Operands.Count} values.");

                    words[Defined(operation, position)] = WordOf(words, operation.Operands[0]);

                    break;

                case MeaningEffect.Add:
                case MeaningEffect.Subtract:
                case MeaningEffect.Multiply:
                case MeaningEffect.Xor:
                case MeaningEffect.Or:
                case MeaningEffect.ShiftRight:
                    words[Defined(operation, position)] = EmittedArithmetic.Computed(words, operation, position);

                    break;

                default:
                    throw new EmissionException(
                        $"A dispatch does not have the effect {operation.Effect} that operation {position} has.");
            }

            position = Next(words, operation, position);
        }

        throw new EmissionException("This routine loops but a dispatch does not.");
    }

    private static int Next(IReadOnlyDictionary<MeaningValue, ulong> words, MeaningOp operation, int position)
    {
        foreach (var (target, condition, whenSet) in operation.Control.Successors)
        {
            if (condition is null) return target;
            if ((WordOf(words, condition) != 0) == whenSet) return target;
        }

        return position + 1;
    }

    private static bool Compared(IReadOnlyDictionary<MeaningValue, ulong> words, MeaningOp operation, int position)
    {
        if (operation.Operands.Count != 2
            || (operation.ReadsSigned && operation.Relation is not MeaningRelation.Equal))
            throw new EmissionException(
                $"Operation {position} compares something other than two magnitudes but a dispatch does not.");

        var left = WordOf(words, operation.Operands[0]);
        var right = WordOf(words, operation.Operands[1]);

        return operation.Relation switch
        {
            MeaningRelation.Equal => left == right,
            MeaningRelation.Less => left < right,
            _ => throw new EmissionException(
                $"A dispatch does not compare by {operation.Relation} as operation {position} does.")
        };
    }

    private static ulong? Invoked(
        IReadOnlyDictionary<MeaningValue, ulong> words,
        MeaningOp operation,
        int position,
        IReadOnlyDictionary<int, MeaningProgram> follows,
        HashSet<int> following,
        ICollection<(int Callee, IReadOnlyList<ulong> Words)>? invoked)
    {
        if (operation.Callee is not { } callee || !follows.TryGetValue(callee, out var called))
            throw new EmissionException(
                $"Operation {position} invokes a routine that this reading was not given.");

        if (!following.Add(callee))
            throw new EmissionException(
                $"Operation {position} invokes a routine already being followed but a dispatch does not recur.");

        List<ulong> stated = [];
        foreach (var operand in operation.Operands) stated.Add(WordOf(words, operand));

        invoked?.Add((callee, stated));
        var result = Follow(called, stated, follows, following, invoked);
        following.Remove(callee);

        return result;
    }

    private static MeaningValue Defined(MeaningOp operation, int position)
    {
        return operation.Result
               ?? throw new EmissionException($"Operation {position} defines no value and nothing reads it.");
    }

    private static ulong WordOf(IReadOnlyDictionary<MeaningValue, ulong> words, MeaningValue value)
    {
        if (value.Lifetime is LifetimeClass.Constant) return unchecked((ulong)value.Bits);

        return words.TryGetValue(value, out var word)
            ? word
            : throw new EmissionException($"Value {value.Id} has nothing this reading was given.");
    }
}
