using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit.Masked;

// The host divides plain numbers only. A dividend is two random words less a third one and each of them is divided on
// its own. The host sees the sign of the dividend and the whole divisor.
internal sealed partial class MaskedArithmetic
{
    /// <summary>A third word below 2^62 added to a number below 2^63 never wraps.</summary>
    private const int ThirdShift = 2;

    private static readonly MeaningType SignedWord = new(64, true, false, false);

    /// <summary>Writes the quotient or the remainder of a division by a number that is not zero.</summary>
    public MaskedWord Divide(
        MaskedWord dividend, MeaningValue divisor, bool signed, bool keepsRemainder, ValueCode to)
    {
        dividend = Bits(dividend.Mask is null ? Encode(dividend, new ValueCode(_draw())) : dividend);

        var negative = WordMasks.Negated(_target, TopOf(dividend));
        var turns = Constant(0);
        if (signed)
        {
            var opposite = ShiftSigned(divisor, TopBit);
            turns = keepsRemainder ? negative : Xor(negative, opposite);
            divisor = Turn(divisor, opposite);
        }

        // The complement of a negative number is its magnitude less one. Without its top bit any number is below 2^63.
        var parts = Offset(
            signed ? Xor(dividend, MaskedWord.Plain(negative)) : And(dividend, MaskedWord.Plain(Constant(~Top))));
        var words = new DividedWords(_target, divisor);
        var added = words.Only(words.Divide(Constant(signed ? 1 : Top)), negative);

        var third = Shift(MeaningEffect.ShiftRight, _fresh(), ThirdShift);
        var second = parts.Rest!;
        var first = WordMasks.Sum(_target, parts.Masked, Subtract(third, Constant(parts.Constant)));
        var wraps = WordMasks.Negated(
            _target,
            _target.Compute(
                MeaningEffect.Convert,
                Word,
                [_target.Compare(MeaningRelation.Greater, first, WordMasks.Not(_target, second))]));
        var half = words.Negate(words.Divide(Constant(Top)));

        // The constant goes in first. The quotients of the words would otherwise join to the result.
        var constant = _draw();
        var known = words.Divide(second);
        known = known with { Times = WordMasks.Sum(_target, known.Times, Turn(Constant(constant), turns)) };
        known = words.Add(known, words.Negate(words.Divide(third)));
        known = words.Add(known, added);
        known = words.Add(known, words.Only(words.Add(half, half), wraps));

        var last = words.Divide(first);
        var carry = words.Carry(last, known);

        return Join(
            keepsRemainder
                ? new OffsetWord(Turn(last.Rest, turns), Turn(words.Reduce(known, carry), turns), 0)
                : new OffsetWord(Turn(last.Times, turns), Turn(Subtract(known.Times, carry), turns), constant),
            to);
    }

    /// <summary>Writes a division by a power of two without a division.</summary>
    public MaskedWord DivideByPower(MaskedWord dividend, int power, bool signed, bool keepsRemainder, ValueCode to)
    {
        var below = (1UL << power) - 1;
        if (!signed)
            return keepsRemainder
                ? And(dividend, MaskedWord.Plain(Constant(below)))
                : OnBits(
                    dividend, word => Shift(MeaningEffect.ShiftRight, word, power), constant => constant >> power);

        // A negative number is rounded up by adding everything below the divisor first.
        var sign = OnBits(
            dividend, word => ShiftSigned(word, TopBit), constant => unchecked((ulong)((long)constant >> TopBit)));
        var raised = Add(dividend, And(sign, MaskedWord.Plain(Constant(below))), new ValueCode(_draw()));

        return keepsRemainder
            ? Subtract(dividend, And(raised, MaskedWord.Plain(Constant(~below))), to)
            : OnBits(
                raised, word => ShiftSigned(word, power), constant => unchecked((ulong)((long)constant >> power)));
    }

    /// <summary>Writes the value itself.</summary>
    public MeaningValue Open(MaskedWord word)
    {
        if (word.Mask is not { } mask) return word.Masked;

        return word.Code.Offsets
            ? Subtract(Xor(word.Masked, mask), Constant(word.Code.Constant))
            : Xor(word.Masked, Xor(mask, word.Code.Constant));
    }

    private MeaningValue TopOf(MaskedWord word)
    {
        return Open(OnBits(
            word, half => Shift(MeaningEffect.ShiftRight, half, TopBit), constant => constant >> TopBit));
    }

    /// <summary>Writes the negation of a word if every bit of another is set and the word if none is.</summary>
    private MeaningValue Turn(MeaningValue word, MeaningValue set)
    {
        return Subtract(Xor(word, set), set);
    }

    private MeaningValue ShiftSigned(MeaningValue word, int by)
    {
        var signed = _target.Compute(MeaningEffect.Convert, SignedWord, [word]);

        return _target.Compute(
            MeaningEffect.Convert,
            Word,
            [_target.Compute(MeaningEffect.ShiftRight, SignedWord, [signed, _target.Constant(Word, by)])]);
    }
}
