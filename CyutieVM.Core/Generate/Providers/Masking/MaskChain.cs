using System.Numerics;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Protection.Mba;

namespace CyutieVM.Core.Generate.Providers.Masking;

/// <summary>A random run of steps between a value and the word that is stored for it.</summary>
internal sealed class MaskChain
{
    /// <summary>How many keys a site has for the steps to take.</summary>
    public const int Keys = 2;

    private const int LeastSteps = 3;
    private const int StepSpan = 3;
    private const int LeastMixes = 4;
    private const int MixSpan = 2;
    private const int Width = 64;
    private const ulong Lower = uint.MaxValue;
    private const ulong Operations = (ulong)MaskOperation.Fold + 1;

    private static readonly MeaningType Word = WordMasks.Word;

    private MaskChain(IReadOnlyList<MaskStep> steps)
    {
        Steps = steps;
    }

    public IReadOnlyList<MaskStep> Steps { get; }

    /// <summary>Chooses a chain that takes a key and mixes arithmetic with moves of bits.</summary>
    public static MaskChain Choose(WordStream words)
    {
        while (true)
        {
            var count = LeastSteps + (int)(words.Next() % StepSpan);
            List<MaskStep> steps = [];

            // The value has just been XORed with its first key. Another XOR would only change that key.
            var previous = MaskOperation.Xor;
            while (steps.Count < count)
            {
                var operation = (MaskOperation)(words.Next() % Operations);
                if (Merges(previous, operation)) continue;

                steps.Add(new MaskStep(
                    operation,
                    (int)(words.Next() % Keys),
                    operation is MaskOperation.Fold
                        ? Width / 2 + (int)(words.Next() % (Width / 2 - 1))
                        : 1 + (int)(words.Next() % (Width - 1)),
                    words.Next() | 1UL));
                previous = operation;
            }

            // Without a key the words of neighboring locations can be evenly spaced.
            if (steps.Exists(step => TakesKey(step.Operation))
                && steps.Exists(step => IsArithmetic(step.Operation))
                && steps.Exists(step => !IsArithmetic(step.Operation)))
                return new MaskChain(steps);
        }
    }

    /// <summary>
    ///     Chooses a chain in which each half of the value masks the other in turn. How two values differ does not show
    ///     in the words stored for them.
    /// </summary>
    public static MaskChain ChooseMixes(WordStream words)
    {
        var count = LeastMixes + (int)(words.Next() % MixSpan);
        var first = words.Next() % 2;

        return new MaskChain(
        [
            .. Enumerable.Range(0, count).Select(at => new MaskStep(
                ((ulong)at + first) % 2 == 0 ? MaskOperation.MixUpper : MaskOperation.MixLower,
                (int)(words.Next() % Keys),
                Width / 2,
                words.Next() | 1UL))
        ]);
    }

    public ulong Apply(ulong value, IReadOnlyList<ulong> keys)
    {
        foreach (var step in Steps)
            value = step.Operation switch
            {
                MaskOperation.Add => value + keys[step.Key],
                MaskOperation.Subtract => value - keys[step.Key],
                MaskOperation.Xor => value ^ keys[step.Key],
                MaskOperation.Multiply => value * step.Factor,
                MaskOperation.Rotate => BitOperations.RotateLeft(value, step.Amount),
                MaskOperation.MixUpper => value ^ ((((value & Lower) + keys[step.Key]) * step.Factor) & ~Lower),
                MaskOperation.MixLower =>
                    value ^ ((((value >> step.Amount) + keys[step.Key]) * step.Factor) >> step.Amount),
                _ => value ^ (value >> step.Amount)
            };

        return value;
    }

    public MeaningValue WriteApply(IEngineTarget target, MeaningValue value, Func<int, MeaningValue> key)
    {
        foreach (var step in Steps)
            value = step.Operation switch
            {
                MaskOperation.Add => Compute(MeaningEffect.Add, value, key(step.Key)),
                MaskOperation.Subtract => Compute(MeaningEffect.Subtract, value, key(step.Key)),
                MaskOperation.Xor => Compute(MeaningEffect.Xor, value, key(step.Key)),
                MaskOperation.Multiply => Compute(MeaningEffect.Multiply, value, Constant(step.Factor)),
                MaskOperation.Rotate => Rotated(value, step.Amount),
                MaskOperation.MixUpper => Compute(
                    MeaningEffect.Xor,
                    value,
                    Compute(
                        MeaningEffect.And,
                        Mixed(Compute(MeaningEffect.And, value, Constant(Lower)), step),
                        Constant(~Lower))),
                MaskOperation.MixLower => Compute(
                    MeaningEffect.Xor,
                    value,
                    ShiftedRight(Mixed(ShiftedRight(value, step.Amount), step), step.Amount)),
                _ => Folded(value, step.Amount)
            };

        return value;

        MeaningValue Compute(MeaningEffect effect, MeaningValue left, MeaningValue right)
        {
            return target.Compute(effect, Word, [left, right]);
        }

        MeaningValue Constant(ulong constant)
        {
            return target.Constant(Word, unchecked((long)constant));
        }

        MeaningValue Rotated(MeaningValue turned, int amount)
        {
            return WordMasks.Either(
                target,
                Compute(MeaningEffect.ShiftLeft, turned, Constant((ulong)amount)),
                Compute(MeaningEffect.ShiftRight, turned, Constant((ulong)(Width - amount))));
        }

        MeaningValue Folded(MeaningValue folded, int amount)
        {
            return Compute(MeaningEffect.Xor, folded, ShiftedRight(folded, amount));
        }

        MeaningValue Mixed(MeaningValue half, MaskStep step)
        {
            return Compute(
                MeaningEffect.Multiply,
                Compute(MeaningEffect.Add, half, key(step.Key)),
                Constant(step.Factor));
        }

        MeaningValue ShiftedRight(MeaningValue shifted, int amount)
        {
            return Compute(MeaningEffect.ShiftRight, shifted, Constant((ulong)amount));
        }
    }

    /// <summary>Returns the chain that takes this one back.</summary>
    public MaskChain Reversed()
    {
        return new MaskChain([.. Steps.Reverse().Select(Opposite)]);
    }

    private static MaskStep Opposite(MaskStep step)
    {
        return step.Operation switch
        {
            MaskOperation.Add => step with { Operation = MaskOperation.Subtract },
            MaskOperation.Subtract => step with { Operation = MaskOperation.Add },
            MaskOperation.Multiply => step with { Factor = ZMod64.Inverse(step.Factor) },
            MaskOperation.Rotate => step with { Amount = Width - step.Amount },
            _ => step
        };
    }

    private static bool Merges(MaskOperation first, MaskOperation second)
    {
        return first == second || IsSum(first) && IsSum(second);
    }

    private static bool TakesKey(MaskOperation operation)
    {
        return IsSum(operation) || operation is MaskOperation.Xor;
    }

    private static bool IsSum(MaskOperation operation)
    {
        return operation is MaskOperation.Add or MaskOperation.Subtract;
    }

    private static bool IsArithmetic(MaskOperation operation)
    {
        return IsSum(operation) || operation is MaskOperation.Multiply;
    }
}
