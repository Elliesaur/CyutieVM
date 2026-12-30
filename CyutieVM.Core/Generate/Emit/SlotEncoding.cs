using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Writes one relation in the form that one slot of a variant uses.</summary>
internal static class SlotEncoding
{
    /// <summary>Writes the exclusive or of two values with a value that cancels itself.</summary>
    public static MeaningValue Xored(
        IEngineTarget target, MeaningValue left, MeaningValue right, ulong spelling)
    {
        if (spelling == 0)
            return target.Compute(MeaningEffect.Xor, WordMasks.Word, [left, right]);

        var word = target.Constant(WordMasks.Word, unchecked((long)spelling));

        return target.Compute(
            MeaningEffect.Xor,
            WordMasks.Word,
            [
                target.Compute(MeaningEffect.Xor, WordMasks.Word, [left, word]),
                target.Compute(MeaningEffect.Xor, WordMasks.Word, [right, word])
            ]);
    }
}
