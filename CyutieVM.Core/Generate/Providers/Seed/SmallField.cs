using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Seed;

/// <summary>Arithmetic modulo the prime 2^31 - 1. A product of two of its numbers fits in one word.</summary>
internal static class SmallField
{
    public const int Bits = 31;

    public const ulong Prime = (1UL << Bits) - 1;

    private static readonly MeaningType Word = WordMasks.Word;

    public static ulong Inverse(ulong value)
    {
        var inverse = 1UL;
        for (var left = Prime - 2; left > 0; left >>= 1)
        {
            if ((left & 1) != 0) inverse = inverse * value % Prime;

            value = value * value % Prime;
        }

        return inverse;
    }

    /// <summary>Writes a word below 2^62 modulo the prime.</summary>
    public static MeaningValue WriteReduced(IEngineTarget target, MeaningValue value)
    {
        var once = Folded(target, value);
        var twice = Folded(target, once);
        var prime = target.Constant(Word, (long)Prime);

        return target.Compute(
            MeaningEffect.Subtract,
            Word,
            [twice, WordMasks.Both(target, prime, WordMasks.Same(target, twice, prime))]);
    }

    public static MeaningValue WriteProduct(IEngineTarget target, MeaningValue left, MeaningValue right)
    {
        return WriteReduced(target, target.Compute(MeaningEffect.Multiply, Word, [left, right]));
    }

    private static MeaningValue Folded(IEngineTarget target, MeaningValue value)
    {
        return WordMasks.Sum(
            target,
            WordMasks.Both(target, value, target.Constant(Word, (long)Prime)),
            target.Compute(MeaningEffect.ShiftRight, Word, [value, target.Constant(Word, Bits)]));
    }
}
