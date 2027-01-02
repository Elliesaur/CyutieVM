using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit.Masked;

/// <summary>Writes arithmetic over plain numbers that are kept as multiples of one divisor.</summary>
internal sealed class DividedWords
{
    private readonly IEngineTarget _target;
    private readonly MeaningValue _divisor;

    public DividedWords(IEngineTarget target, MeaningValue divisor)
    {
        _target = target;
        _divisor = divisor;
    }

    private static MeaningType Word => WordMasks.Word;

    public DividedWord Divide(MeaningValue number)
    {
        var times = _target.Compute(MeaningEffect.Divide, Word, [number, _divisor]);

        return new DividedWord(
            times, Subtract(number, _target.Compute(MeaningEffect.Multiply, Word, [times, _divisor])));
    }

    public DividedWord Add(DividedWord left, DividedWord right)
    {
        var carry = Carry(left, right);

        return new DividedWord(
            Subtract(WordMasks.Sum(_target, left.Times, right.Times), carry),
            WordMasks.Sum(_target, left.Rest, Reduce(right, carry)));
    }

    public DividedWord Negate(DividedWord word)
    {
        // The remainder goes up to the next multiple unless there is none.
        var some = WordMasks.AnyBitSet(_target, word.Rest);

        return new DividedWord(
            Subtract(some, word.Times), WordMasks.Both(_target, Subtract(_divisor, word.Rest), some));
    }

    /// <summary>Writes all ones if two remainders add up to at least the divisor and zero otherwise.</summary>
    public MeaningValue Carry(DividedWord left, DividedWord right)
    {
        return WordMasks.Negated(
            _target,
            _target.Compute(
                MeaningEffect.Convert,
                Word,
                [
                    _target.Compare(
                        MeaningRelation.GreaterOrEqual, left.Rest, Subtract(_divisor, right.Rest))
                ]));
    }

    /// <summary>Takes the divisor from a remainder on a carry. Only its sum with the other one is right.</summary>
    public MeaningValue Reduce(DividedWord word, MeaningValue carry)
    {
        return Subtract(word.Rest, WordMasks.Both(_target, _divisor, carry));
    }

    /// <summary>Writes the number if every bit of a word is set and zero if none is.</summary>
    public DividedWord Only(DividedWord word, MeaningValue set)
    {
        return new DividedWord(
            WordMasks.Both(_target, word.Times, set), WordMasks.Both(_target, word.Rest, set));
    }

    private MeaningValue Subtract(MeaningValue left, MeaningValue right)
    {
        return _target.Compute(MeaningEffect.Subtract, Word, [left, right]);
    }
}
