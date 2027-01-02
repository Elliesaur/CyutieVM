using System.Numerics;
using CyutieVM.Core.Generate.Emit.Masked;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

// The masked half of `ProgramDriver` does arithmetic over operands kept as two words. Its methods return null when that
// does not apply and the operation is then written over the values themselves.
internal sealed partial class ProgramDriver
{
    private const int ShiftBits = 63;

    /// <summary>The smallest magnitude of a number that is kept as two words.</summary>
    private const long LeastSplit = 1L << 16;

    private MeaningValue? ComputeMasked(MeaningOp operation, IReadOnlyList<MeaningValue> words)
    {
        if (StartMasks(words) is not { } masked) return null;

        var parts = words.Select(MaskedOf).ToList();
        var to = CodeOfResult(operation);
        MaskedWord? result = operation.Effect switch
        {
            MeaningEffect.Add => masked.Add(parts[0], parts[1], to),
            MeaningEffect.Subtract => masked.Subtract(parts[0], parts[1], to),
            MeaningEffect.Multiply => masked.Multiply(parts[0], parts[1], to),
            MeaningEffect.And => masked.And(parts[0], parts[1]),
            MeaningEffect.Or => masked.Or(parts[0], parts[1]),
            MeaningEffect.Xor => masked.Xor(parts[0], parts[1]),
            MeaningEffect.Complement => masked.Not(parts[0]),
            MeaningEffect.ShiftLeft or MeaningEffect.ShiftRight => ShiftMasked(masked, operation, parts[0], words[1]),
            MeaningEffect.Divide or MeaningEffect.Remainder =>
                DivideMasked(masked, operation, parts[0], words[1], to),
            MeaningEffect.Select => masked.Select(IsSet(words[0]) ?? words[0], parts[1], parts[2], to),
            _ => null
        };

        return result is { } held ? Whole(held) : null;
    }

    /// <summary>Writes a constant of the program as two words. Returns <c>null</c> for a small one.</summary>
    private MeaningValue? SplitConstant(MeaningValue value)
    {
        var bits = value.Bits;
        if (_masks is not { } masks || bits is > -LeastSplit and < LeastSplit) return null;

        var (mask, code) = (masks.DrawFixed(), masks.DrawFixed());
        var number = IsNumber(value);

        return _build.Target.Split(
            _build.Target.StatedConstant(WordMasks.Word, unchecked((long)((ulong)bits ^ mask ^ code)), number),
            _build.Target.StatedConstant(WordMasks.Word, unchecked((long)mask), number),
            new ValueCode(code));
    }

    /// <summary>
    ///     Returns whether a constant is only computed with. An engine counts only the numbers it states for its own
    ///     program.
    /// </summary>
    private bool IsNumber(MeaningValue value)
    {
        return _numbersBelow is { } below
            ? below.Contains(value.Bits)
            : value.Bits is (<= -LeastSplit or >= LeastSplit) && !_steering.Contains(value);
    }

    private MeaningValue? ConvertMasked(IReadOnlyList<MeaningValue> words, MeaningType type)
    {
        if (type.IsFloating || StartMasks(words) is not { } masked) return null;

        return Whole(masked.OnBits(
            MaskedOf(words[0]),
            word => Widen(_build.Target.Compute(MeaningEffect.Convert, type, [word])),
            word => Narrow(word, type)));
    }

    private static ulong Narrow(ulong word, MeaningType type)
    {
        var dropped = 64 - type.Bits;

        return type.IsSigned ? unchecked((ulong)((long)(word << dropped) >> dropped)) : word << dropped >> dropped;
    }

    private MeaningValue? CompareMasked(MeaningRelation relation, IReadOnlyList<MeaningValue> words, bool signed)
    {
        if (StartMasks(words) is not { } masked) return null;

        var (left, right) = (MaskedOf(words[0]), MaskedOf(words[1]));

        return relation switch
        {
            MeaningRelation.Equal => Widen(masked.Same(left, right)),
            MeaningRelation.NotEqual => Opposite(Widen(masked.Same(left, right))),
            MeaningRelation.Less => masked.Less(left, right, signed),
            MeaningRelation.Greater => masked.Less(right, left, signed),
            MeaningRelation.LessOrEqual => Opposite(masked.Less(right, left, signed)),
            MeaningRelation.GreaterOrEqual => Opposite(masked.Less(left, right, signed)),
            _ => null
        };
    }

    private MaskedWord DivideMasked(
        MaskedArithmetic masked, MeaningOp operation, MaskedWord dividend, MeaningValue divisor, ValueCode to)
    {
        var keepsRemainder = operation.Effect is MeaningEffect.Remainder;

        return divisor.Lifetime is LifetimeClass.Constant && BitOperations.IsPow2(divisor.Bits)
            ? masked.DivideByPower(
                dividend, BitOperations.TrailingZeroCount(divisor.Bits), operation.ReadsSigned, keepsRemainder, to)
            : masked.Divide(dividend, masked.Open(MaskedOf(divisor)), operation.ReadsSigned, keepsRemainder, to);
    }

    private MaskedWord ShiftMasked(MaskedArithmetic masked, MeaningOp operation, MaskedWord word, MeaningValue by)
    {
        var target = _build.Target;
        var type = operation.Effect is MeaningEffect.ShiftRight ? ReadType(operation) : WordMasks.Word;
        MeaningValue Shift(MeaningValue half, MeaningValue count)
        {
            return Widen(target.Compute(
                operation.Effect,
                type,
                [half.Type.Equals(type) ? half : target.Compute(MeaningEffect.Convert, type, [half]), count]));
        }

        if (by.Lifetime is LifetimeClass.Constant)
        {
            var count = (int)(by.Bits & ShiftBits);

            return masked.OnBits(
                word,
                half => Shift(half, by),
                constant => operation.Effect is MeaningEffect.ShiftLeft ? constant << count
                    : operation.ReadsSigned ? unchecked((ulong)((long)constant >> count)) : constant >> count);
        }

        if (target.PartsOf(by) is not null)
        {
            var kept = masked.And(MaskedOf(by), new MaskedWord(target.Constant(WordMasks.Word, ShiftBits), null));
            by = target.Compute(
                MeaningEffect.Xor,
                WordMasks.Word,
                [
                    kept.Masked,
                    target.Compute(
                        MeaningEffect.Xor,
                        WordMasks.Word,
                        [kept.Mask!, target.Constant(WordMasks.Word, unchecked((long)kept.Code.Constant))])
                ]);
        }

        return masked.OnBits(word, half => Shift(half, by));
    }

    /// <summary>Writes whether a split value is nonzero. Returns <c>null</c> for a value in one word.</summary>
    private MeaningValue? IsSet(MeaningValue condition)
    {
        if (_build.Target.PartsOf(condition) is not { Mask: { } mask } parts) return null;

        // Zero is stored as the constant of either kind of code.
        return _build.Target.Compare(
            MeaningRelation.NotEqual,
            parts.Masked,
            _build.Target.Compute(
                MeaningEffect.Xor,
                WordMasks.Word,
                [mask, _build.Target.Constant(WordMasks.Word, unchecked((long)parts.Code.Constant))]));
    }

    private MaskedArithmetic? StartMasks(MeaningValue word)
    {
        return StartMasks([word]);
    }

    private MaskedArithmetic? StartMasks(IReadOnlyList<MeaningValue> words)
    {
        if (_masks is not { } masks) return null;

        foreach (var word in words)
            if (_build.Target.PartsOf(word) is { } parts)
            {
                masks.Start(parts.Masked);

                return new MaskedArithmetic(_build.Target, masks.Next, masks.Again, masks.DrawFixed, _carries);
            }

        return null;
    }

    private ValueCode CodeOfResult(MeaningOp operation)
    {
        return operation.Result is { } result && _codes.TryGetValue(result, out var code)
            ? code
            : new ValueCode(_masks!.DrawFixed());
    }

    private MeaningValue Decoded(MeaningValue value, MeaningValue word)
    {
        if (!_codes.TryGetValue(value, out var code)) return word;

        var target = _build.Target;
        var parts = target.PartsOf(word) ?? new MaskedWord(word, target.Constant(WordMasks.Word, 0));

        // A location has its own constant. An exclusive or code can absorb it and an offset code cannot.
        if (!code.Offsets)
            return target.Split(
                parts.Masked, parts.Mask!, new ValueCode(code.Constant ^ parts.Code.Constant));

        var held = target.Compute(
            MeaningEffect.Xor,
            WordMasks.Word,
            [parts.Masked, target.Constant(WordMasks.Word, unchecked((long)parts.Code.Constant))]);

        return target.Split(held, parts.Mask!, code);
    }

    private MeaningValue Encoded(MeaningValue value, MeaningValue word)
    {
        if (!_codes.TryGetValue(value, out var code)) return Handed(word);

        if (StartMasks([word]) is not { } masked)
        {
            _masks!.Start(word);
            masked = new MaskedArithmetic(_build.Target, _masks.Next, _masks.Again, _masks.DrawFixed, _carries);
        }

        var held = masked.Encode(MaskedOf(word), code);

        return _build.Target.Split(held.Masked, held.Mask!);
    }

    /// <summary>Returns a word without an offset code for a reader that computes nothing.</summary>
    private MeaningValue Handed(MeaningValue word)
    {
        if (_build.Target.PartsOf(word) is not { Code.Offsets: true } parts || StartMasks([word]) is not { } masked)
            return word;

        return Whole(masked.Encode(parts, new ValueCode(_masks!.DrawFixed())));
    }

    private MaskedWord MaskedOf(MeaningValue word)
    {
        return _build.Target.PartsOf(word) ?? new MaskedWord(word, null);
    }

    private MeaningValue Whole(MaskedWord word)
    {
        return word.Mask is { } mask ? _build.Target.Split(word.Masked, mask, word.Code) : word.Masked;
    }

    /// <summary>Writes a constant as two halves that are drawn for the place it is used at.</summary>
    private MeaningValue Apart(long constant)
    {
        var target = _build.Target;
        if (_masks is not { } masks) return target.Constant(WordMasks.Word, constant);

        var half = unchecked((long)masks.DrawFixed());

        return target.Split(
            target.Constant(WordMasks.Word, constant ^ half), target.Constant(WordMasks.Word, half));
    }

    private MeaningValue Opposite(MeaningValue answer)
    {
        return _build.Target.Compute(
            MeaningEffect.Xor, WordMasks.Word, [answer, _build.Target.Constant(WordMasks.Word, 1)]);
    }
}
