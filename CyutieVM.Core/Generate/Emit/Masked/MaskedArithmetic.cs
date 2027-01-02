using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit.Masked;

/// <summary>
///     Writes arithmetic over values held as two coded words. No word it forms is one of the values and no two join to
///     one.
/// </summary>
internal sealed partial class MaskedArithmetic
{
    private const int Rounds = 6;

    private const int TopBit = 63;

    private const ulong Top = 1UL << TopBit;

    private readonly IEngineTarget _target;
    private readonly Func<MeaningValue> _fresh;
    private readonly Func<MeaningValue, MeaningValue> _again;
    private readonly Func<ulong> _draw;
    private readonly CarryRoutines? _carries;

    public MaskedArithmetic(
        IEngineTarget target, Func<MeaningValue> fresh, Func<MeaningValue, MeaningValue> again, Func<ulong> draw,
        CarryRoutines? carries = null)
    {
        _again = again;
        _carries = carries;
        _target = target;
        _fresh = fresh;
        _draw = draw;
    }

    private static MeaningType Word => WordMasks.Word;

    public MaskedWord Encode(MaskedWord word, ValueCode to)
    {
        if (word.Code == to && word.Mask is not null) return word;
        if (word.Mask is not { } mask)
        {
            var fresh = _fresh();
            var coded = to.Offsets
                ? WordMasks.Sum(_target, word.Masked, Constant(to.Constant))
                : Xor(word.Masked, to.Constant);

            return new MaskedWord(Xor(coded, fresh), _again(fresh), to);
        }

        return !word.Code.Offsets && !to.Offsets
            ? new MaskedWord(Xor(word.Masked, word.Code.Constant ^ to.Constant), mask, to)
            : Join(Offset(word), to);
    }

    public MaskedWord Xor(MaskedWord left, MaskedWord right)
    {
        left = Bits(left);
        right = Bits(right);

        // Values from the same kind of location have equal constants that would cancel.
        if (left.Mask is not null && left.Code == right.Code) left = Encode(left, new ValueCode(_draw()));

        return new MaskedWord(
            Xor(left.Masked, right.Masked),
            left.Mask is not { } first ? right.Mask : right.Mask is not { } second ? first : Xor(first, second),
            new ValueCode(left.Code.Constant ^ right.Code.Constant));
    }

    public MaskedWord Not(MaskedWord word)
    {
        if (word.Mask is null) return word with { Masked = WordMasks.Not(_target, word.Masked) };

        // The complement of a value is one less than its negation. An offset code needs the masked word inverted too.
        return word.Code.Offsets
            ? new MaskedWord(
                WordMasks.Not(_target, word.Masked), word.Mask, new ValueCode(unchecked(0 - word.Code.Constant), true))
            : word with { Code = new ValueCode(~word.Code.Constant) };
    }

    public MaskedWord And(MaskedWord left, MaskedWord right)
    {
        left = Bits(left);
        right = Bits(right);
        if (left.Mask is not { } leftMask) return Keep(right, left.Masked);
        if (right.Mask is not { } rightMask) return Keep(left, right.Masked);

        // The product of the coded words is the product of the values and three terms with a constant in each. Two of
        // those act on each half alone and the third joins the constant of the result.
        var (first, second) = (left.Code.Constant, right.Code.Constant);
        var to = _draw();
        var mask = _fresh();
        var word = Xor(And(leftMask, right.Masked), Xor(mask, to ^ (first & second)));
        word = Xor(word, And(leftMask, rightMask));
        word = Xor(word, And(left.Masked, rightMask));
        word = Xor(word, And(left.Masked, right.Masked));

        return new MaskedWord(
            Xor(Xor(word, And(left.Masked, second)), And(right.Masked, first)),
            Xor(Xor(_again(mask), And(leftMask, second)), And(rightMask, first)),
            new ValueCode(to));
    }

    public MaskedWord Or(MaskedWord left, MaskedWord right)
    {
        return Not(And(Not(left), Not(right)));
    }

    public MaskedWord Add(MaskedWord left, MaskedWord right, ValueCode to)
    {
        var (first, second) = (Offset(left), Offset(right));

        return Join(
            new OffsetWord(
                WordMasks.Sum(_target, first.Masked, second.Masked),
                first.Rest is not { } one
                    ? second.Rest
                    : second.Rest is not { } two ? one : WordMasks.Sum(_target, one, two),
                unchecked(first.Constant + second.Constant)),
            to);
    }

    public MaskedWord Subtract(MaskedWord left, MaskedWord right, ValueCode to)
    {
        return Join(Difference(left, right), to);
    }

    public MaskedWord Multiply(MaskedWord left, MaskedWord right, ValueCode to)
    {
        var (first, second) = (Offset(left), Offset(right));
        if (first.Rest is null) return Join(Scale(second, first.Masked), to);
        if (second.Rest is null) return Join(Scale(first, second.Masked), to);

        var (one, two) = (first.Rest, second.Rest);
        var blind = _fresh();

        // Taking each constant times the other factor away leaves the product less the product of the constants.
        var word = WordMasks.Sum(_target, Multiply(first.Masked, second.Masked), blind);
        word = Subtract(word, Multiply(second.Masked, Constant(first.Constant)));
        word = Subtract(word, Multiply(first.Masked, Constant(second.Constant)));
        word = WordMasks.Sum(_target, word, Multiply(first.Masked, two));
        word = WordMasks.Sum(_target, word, Multiply(one, second.Masked));
        var rest = Subtract(Multiply(one, two), _again(blind));
        rest = Subtract(rest, Multiply(two, Constant(first.Constant)));
        rest = Subtract(rest, Multiply(one, Constant(second.Constant)));

        return Join(new OffsetWord(word, rest, unchecked(0 - (first.Constant * second.Constant))), to);
    }

    /// <summary>Writes a bitwise operation on both words and on the constant of the code.</summary>
    public MaskedWord OnBits(MaskedWord word, Func<MeaningValue, MeaningValue> write, Func<ulong, ulong> applied)
    {
        word = Bits(word);

        return new MaskedWord(
            write(word.Masked),
            word.Mask is { } mask ? write(mask) : null,
            word.Mask is null ? ValueCode.None : new ValueCode(applied(word.Code.Constant)));
    }

    /// <summary>Writes a bitwise operation whose effect on the constant is known only at run time.</summary>
    public MaskedWord OnBits(MaskedWord word, Func<MeaningValue, MeaningValue> write)
    {
        word = Bits(word);
        if (word.Mask is not { } mask) return word with { Masked = write(word.Masked) };

        var to = _draw();
        var turned = Xor(write(Constant(word.Code.Constant)), to);

        return new MaskedWord(Xor(write(word.Masked), turned), write(mask), new ValueCode(to));
    }

    /// <summary>Writes one where the values are equal and zero where they are not.</summary>
    public MeaningValue Same(MaskedWord left, MaskedWord right)
    {
        if (!left.Code.Offsets && !right.Code.Offsets)
            return _target.Compare(
                MeaningRelation.Equal,
                Xor(left.Masked, right.Masked),
                Xor(Xor(MaskOf(left), MaskOf(right)), left.Code.Constant ^ right.Code.Constant));

        var between = Difference(left, right);

        return _target.Compare(
            MeaningRelation.Equal,
            between.Masked,
            Subtract(Constant(between.Constant), between.Rest ?? Constant(0)));
    }

    /// <summary>Writes one where the first value is below the second and zero where it is not.</summary>
    public MeaningValue Less(MaskedWord left, MaskedWord right, bool signed)
    {
        if (signed)
        {
            // Flipping the top bit of both lets an unsigned comparison order signed numbers.
            left = TurnTop(left);
            right = TurnTop(right);
        }

        left = Bits(left);
        right = Bits(right);
        var between = Subtract(left, right, new ValueCode(_draw()));

        // The top bit of this is the borrow of the subtraction. The two terms never share a bit.
        var borrow = Xor(And(Not(left), right), And(Not(Xor(left, right)), between));

        return TopOf(borrow);
    }

    /// <summary>Writes one if a value is in a span and zero if it is not.</summary>
    public MeaningValue IsWithin(MaskedWord word, MeaningValue first, MeaningValue count)
    {
        var distance = Subtract(word, MaskedWord.Plain(first), new ValueCode(_draw()));

        return Less(distance, MaskedWord.Plain(count), signed: false);
    }

    /// <summary>Writes a product with a number that is no secret.</summary>
    public MaskedWord Multiply(MaskedWord word, MeaningValue by)
    {
        return Multiply(word, MaskedWord.Plain(by), new ValueCode(_draw()));
    }

    /// <summary>Writes a sum with a number that is no secret.</summary>
    public MaskedWord Add(MaskedWord word, MeaningValue by)
    {
        return Add(word, MaskedWord.Plain(by), new ValueCode(_draw()));
    }

    public MaskedWord Select(MeaningValue condition, MaskedWord first, MaskedWord second, ValueCode to)
    {
        first = Encode(first, to);
        second = Encode(second, to);

        return new MaskedWord(
            _target.Compute(MeaningEffect.Select, Word, [condition, first.Masked, second.Masked]),
            _target.Compute(MeaningEffect.Select, Word, [condition, first.Mask!, second.Mask!]),
            to);
    }

    private MaskedWord TurnTop(MaskedWord word)
    {
        // Adding the top bit is the same as flipping it. This holds for both kinds of code.
        return word.Mask is null
            ? word with { Masked = Xor(word.Masked, Top) }
            : word with { Code = word.Code with { Constant = word.Code.Constant ^ Top } };
    }

    private MaskedWord Keep(MaskedWord word, MeaningValue bits)
    {
        if (word.Mask is not { } mask) return word with { Masked = And(word.Masked, bits) };

        // Change the cut constant before applying it to the word. Otherwise the words would join to the value where the
        // constant is clear.
        var to = _draw();

        return new MaskedWord(
            Xor(And(word.Masked, bits), Xor(And(bits, word.Code.Constant), to)), And(mask, bits), new ValueCode(to));
    }

    /// <summary>Returns a value in a code that is not an offset to allow work on each bit alone.</summary>
    private MaskedWord Bits(MaskedWord word)
    {
        return word.Code.Offsets ? Join(Offset(word), new ValueCode(_draw())) : word;
    }

    private OffsetWord Difference(MaskedWord left, MaskedWord right)
    {
        var (first, second) = (Offset(left), Offset(right));
        if (first.Rest is not null && first.Constant == second.Constant)
        {
            // Equal constants would cancel.
            var constant = _draw();
            first = new OffsetWord(
                WordMasks.Sum(_target, first.Masked, Constant(constant)),
                first.Rest,
                unchecked(first.Constant + constant));
        }

        return new OffsetWord(
            Subtract(first.Masked, second.Masked),
            second.Rest is not { } two ? first.Rest : Subtract(first.Rest ?? Constant(0), two),
            unchecked(first.Constant - second.Constant));
    }

    private OffsetWord Scale(OffsetWord word, MeaningValue by)
    {
        // The constant times a factor the engine only knows as it runs is taken away from one half.
        if (word.Constant == 0 || by.Lifetime is LifetimeClass.Constant)
            return new OffsetWord(
                Multiply(word.Masked, by), Multiply(word.Rest!, by), unchecked(word.Constant * (ulong)by.Bits));

        var constant = _draw();
        var taken = Subtract(Multiply(by, Constant(word.Constant)), Constant(constant));

        return new OffsetWord(Subtract(Multiply(word.Masked, by), taken), Multiply(word.Rest!, by), constant);
    }

    /// <summary>Writes a value as two words that add up to it and a constant.</summary>
    private OffsetWord Offset(MaskedWord word)
    {
        if (word.Mask is not { } mask) return new OffsetWord(word.Masked, null, 0);

        var masked = Switch(word.Masked, mask);
        var constant = word.Code.Constant;
        if (word.Code.Offsets || constant == 0) return new OffsetWord(masked, mask, constant);

        // The two words now add up to the value under an exclusive or with the constant. That is the value once twice
        // the bits it shares with the constant are taken away and the constant added.
        var (one, two) = (_draw(), _draw());
        var shared = And(mask, constant);

        return new OffsetWord(
            Subtract(WordMasks.Sum(_target, masked, Constant(one)), Once(Switch(And(word.Masked, constant), shared))),
            Subtract(WordMasks.Sum(_target, mask, Constant(two)), Once(shared)),
            unchecked(one + two - constant));
    }

    /// <summary>Turns a Boolean mask into an arithmetic mask without forming the unmasked word.</summary>
    private MeaningValue Switch(MeaningValue masked, MeaningValue mask)
    {
        // Goubin, "A Sound Method for Switching between Boolean and Arithmetic Masking", CHES 2001.
        var blind = _fresh();
        var first = Xor(Subtract(Xor(masked, blind), blind), masked);
        var folded = Xor(blind, mask);

        return Xor(Subtract(Xor(masked, folded), folded), first);
    }

    /// <summary>Writes in a given code the value that two words and a constant add up to.</summary>
    private MaskedWord Join(OffsetWord word, ValueCode to)
    {
        // Coron and others, "Conversion from Arithmetic to Boolean Masking with Logarithmic Complexity", FSE 2015.
        var rest = word.Rest ?? throw new EmissionException("A value with one word has no mask to join.");
        var mask = _fresh();
        var blind = _fresh();
        if (to.Offsets)
        {
            var offset = to.Constant == word.Constant
                ? word.Masked
                : WordMasks.Sum(_target, word.Masked, Constant(unchecked(to.Constant - word.Constant)));
            var makes = Xor(Xor(mask, And(Xor(offset, blind), rest)), And(blind, rest));
            makes = Carry(Xor(Xor(offset, mask), rest), makes, mask, blind);

            return new MaskedWord(Xor(offset, Once(makes)), Xor(rest, Once(mask)), to);
        }

        // The constant is a third number to add. The three are first reduced to two that each have their own mask. Two
        // bare words that add up to the value would join to it.
        var (left, constant) = (word.Masked, unchecked(0 - word.Constant));
        if (constant == 0)
        {
            constant = _draw();
            left = Subtract(left, Constant(constant));
        }

        var spare = _fresh();
        var sum = Xor(Xor(left, spare), rest);
        var both = Xor(Xor(blind, And(Xor(left, mask), rest)), And(mask, rest));
        both = Xor(Xor(both, And(sum, constant)), And(spare, constant));
        sum = Xor(sum, constant);
        var (moved, under) = (Once(both), Once(blind));

        var joint = Xor(spare, under);
        var passes = Xor(sum, moved);
        var third = _fresh();
        var starts = And(sum, moved, spare, under, third);
        var carried = Carry(Xor(Xor(passes, third), joint), starts, third, mask);

        return new MaskedWord(Xor(Xor(passes, to.Constant), Once(carried)), Xor(joint, Once(third)), to);
    }

    /// <summary>
    ///     Writes the carries of a sum from the bits that pass a carry and the bits that make one. Inputs and result
    ///     are under one mask.
    /// </summary>
    public static MeaningValue WriteCarry(
        IEngineTarget target,
        MeaningValue passes,
        MeaningValue makes,
        MeaningValue mask,
        MeaningValue blind,
        MeaningValue spare)
    {
        var writer = new MaskedArithmetic(target, () => spare, held => held, () => 0);
        for (var round = 0; round < Rounds; round++)
        {
            var distance = 1 << round;
            var moved = writer.Move(makes, mask, blind, distance);
            makes = writer.Xor(writer.Xor(makes, writer.And(passes, moved, mask, blind, spare)), spare);
            if (round == Rounds - 1) break;

            var passed = writer.And(passes, writer.Move(passes, mask, blind, distance), mask, blind, spare);
            passes = writer.Xor(writer.Xor(passed, mask), spare);
        }

        return makes;
    }

    private MeaningValue Carry(MeaningValue passes, MeaningValue makes, MeaningValue mask, MeaningValue blind)
    {
        return _carries is { } carries
            ? carries.Call([passes, makes, mask, blind, _fresh()])
            : WriteCarry(_target, passes, makes, mask, blind, _fresh());
    }

    /// <summary>Shifts a word under one mask left and returns it under another.</summary>
    private MeaningValue Move(MeaningValue word, MeaningValue mask, MeaningValue under, int distance)
    {
        return Xor(
            Xor(under, Shift(MeaningEffect.ShiftLeft, word, distance)),
            Shift(MeaningEffect.ShiftLeft, mask, distance));
    }

    /// <summary>Writes the AND of two masked words under a third mask.</summary>
    private MeaningValue And(
        MeaningValue left, MeaningValue right, MeaningValue leftMask, MeaningValue rightMask, MeaningValue under)
    {
        var word = Xor(under, And(left, right));
        word = Xor(word, And(left, rightMask));
        word = Xor(word, And(leftMask, right));

        return Xor(word, And(leftMask, rightMask));
    }

    private MeaningValue MaskOf(MaskedWord word)
    {
        return word.Mask ?? Constant(0);
    }

    private MeaningValue Constant(ulong bits)
    {
        return _target.Constant(Word, unchecked((long)bits));
    }

    private MeaningValue Once(MeaningValue word)
    {
        return Shift(MeaningEffect.ShiftLeft, word, 1);
    }

    private MeaningValue Xor(MeaningValue left, ulong constant)
    {
        return constant == 0 ? left : Xor(left, Constant(constant));
    }

    private MeaningValue Xor(MeaningValue left, MeaningValue right)
    {
        return _target.Compute(MeaningEffect.Xor, Word, [left, right]);
    }

    private MeaningValue And(MeaningValue left, ulong constant)
    {
        return And(left, Constant(constant));
    }

    private MeaningValue And(MeaningValue left, MeaningValue right)
    {
        return WordMasks.Both(_target, left, right);
    }

    private MeaningValue Subtract(MeaningValue left, MeaningValue right)
    {
        return _target.Compute(MeaningEffect.Subtract, Word, [left, right]);
    }

    private MeaningValue Multiply(MeaningValue left, MeaningValue right)
    {
        return _target.Compute(MeaningEffect.Multiply, Word, [left, right]);
    }

    private MeaningValue Shift(MeaningEffect effect, MeaningValue word, int by)
    {
        return _target.Compute(effect, Word, [word, _target.Constant(Word, by)]);
    }

    /// <summary>Two words that add up to a value and a constant.</summary>
    private readonly record struct OffsetWord(MeaningValue Masked, MeaningValue? Rest, ulong Constant);
}
