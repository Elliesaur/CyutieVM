using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Writes predicates as arithmetic that yields all ones or zero.</summary>
internal static class WordMasks
{
    private const long TopBit = 63;

    public static MeaningType Word { get; } = new(64, false, false, false);

    /// <summary>Writes all ones if a value is nonzero and zero otherwise.</summary>
    public static MeaningValue AnyBitSet(IEngineTarget target, MeaningValue value)
    {
        var folded = target.Compute(MeaningEffect.Or, Word, [value, Negated(target, value)]);

        return Negated(
            target,
            target.Compute(MeaningEffect.ShiftRight, Word, [folded, target.Constant(Word, TopBit)]));
    }

    /// <summary>Writes all ones if two values are equal and zero otherwise.</summary>
    public static MeaningValue Same(IEngineTarget target, MeaningValue left, MeaningValue right)
    {
        return Not(target, AnyBitSet(target, target.Compute(MeaningEffect.Xor, Word, [left, right])));
    }

    /// <summary>Writes all ones if one value does not exceed another and zero otherwise.</summary>
    public static MeaningValue AtMost(IEngineTarget target, MeaningValue value, MeaningValue bound)
    {
        var room = target.Compute(MeaningEffect.Subtract, Word, [bound, value]);

        return Both(target, Clear(target, room), Clear(target, value));
    }

    /// <summary>Writes all ones if a value's sign bit is clear and zero otherwise.</summary>
    public static MeaningValue Clear(IEngineTarget target, MeaningValue value)
    {
        var sign = target.Compute(MeaningEffect.ShiftRight, Word, [value, target.Constant(Word, TopBit)]);

        return target.Compute(MeaningEffect.Subtract, Word, [sign, target.Constant(Word, 1)]);
    }

    public static MeaningValue Negated(IEngineTarget target, MeaningValue value)
    {
        return target.Compute(MeaningEffect.Subtract, Word, [target.Constant(Word, 0), value]);
    }

    public static MeaningValue Not(IEngineTarget target, MeaningValue value)
    {
        return target.Compute(MeaningEffect.Complement, Word, [value]);
    }

    public static MeaningValue Both(IEngineTarget target, MeaningValue left, MeaningValue right)
    {
        return target.Compute(MeaningEffect.And, Word, [left, right]);
    }

    public static MeaningValue Either(IEngineTarget target, MeaningValue left, MeaningValue right)
    {
        return target.Compute(MeaningEffect.Or, Word, [left, right]);
    }

    public static MeaningValue Sum(IEngineTarget target, MeaningValue left, MeaningValue right)
    {
        return target.Compute(MeaningEffect.Add, Word, [left, right]);
    }
}
