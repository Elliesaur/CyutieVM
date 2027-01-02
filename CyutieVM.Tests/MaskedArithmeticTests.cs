using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Masked;
using CyutieVM.Core.Generate.Meaning;
using Xunit;

namespace CyutieVM.Tests;

public sealed class MaskedArithmeticTests
{
    private const int Draws = 40;

    private const ulong SmallQuotient = 16;

    private static readonly Random Source = new(20261227);

    private static readonly ulong[] Edges = [0, 1, 2, ulong.MaxValue, 1UL << 63, (1UL << 63) - 1, 0x0123456789ABCDEF];

    [Fact]
    public void EveryOperationAnswersAsPlainArithmeticAndNoTwoWordsJoinToAValue()
    {
        Check((masked, left, right, _) => masked.Xor(left, right), (left, right) => left ^ right);
        Check((masked, left, right, _) => masked.And(left, right), (left, right) => left & right);
        Check((masked, left, right, _) => masked.Or(left, right), (left, right) => left | right);
        Check((masked, left, _, _) => masked.Not(left), (left, _) => ~left);
        Check((masked, left, right, to) => masked.Add(left, right, to), (left, right) => unchecked(left + right));
        Check((masked, left, right, to) => masked.Subtract(left, right, to), (left, right) => unchecked(left - right));
        Check((masked, left, right, to) => masked.Multiply(left, right, to), (left, right) => unchecked(left * right));
        Check((masked, left, _, to) => masked.Encode(left, to), (left, _) => left);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LessOrdersAsPlainArithmeticDoes(bool signed)
    {
        foreach (var (left, right) in Pairs())
        {
            var run = new Run(left, right);
            run.Write((target, masked, first, second, _) => target.Return(masked.Less(first, second, signed)));

            Assert.Equal((signed ? (long)left < (long)right : left < right) ? 1UL : 0UL, run.Answer());
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void DivisionAnswersAsTheHostDoesAndNeverFormsTheDividend(bool signed, bool keepsRemainder)
    {
        ulong Divide(ulong left, ulong right, bool remains)
        {
            return signed
                ? unchecked((ulong)(remains ? (long)left % (long)right : (long)left / (long)right))
                : remains ? left % right : left / right;
        }

        foreach (var (left, right) in Pairs().Concat(SmallPairs()))
        {
            if (right == 0 || (signed && left == 1UL << 63 && right == ulong.MaxValue)) continue;

            var run = new Run(left, right);
            Assert.Equal(
                Divide(left, right, keepsRemainder),
                run.Write((masked, first, second, to) =>
                    masked.Divide(first, masked.Open(second), signed, keepsRemainder, to)));

            // With a small quotient the dividend is only a few divisors more than its remainder.
            var times = Divide(left, right, false);
            if (ulong.PopCount(left) is > 8 and < 56 && times is >= SmallQuotient and <= ulong.MaxValue - SmallQuotient
                && right is > 1 and < ulong.MaxValue)
                Assert.Null(run.FindForming(left));
        }

        for (var power = 0; power < 63; power++)
            foreach (var left in Edges.Append(Draw()))
                Assert.Equal(
                    Divide(left, 1UL << power, keepsRemainder),
                    new Run(left, 0).Write((masked, first, _, to) =>
                        masked.DivideByPower(first, power, signed, keepsRemainder, to)));
    }

    private static void Check(
        Func<MaskedArithmetic, MaskedWord, MaskedWord, ValueCode, MaskedWord> write, Func<ulong, ulong, ulong> plain)
    {
        foreach (var (left, right) in Pairs())
        {
            var run = new Run(left, right);
            Assert.Equal(plain(left, right), run.Write(write));

            // Values with very few or very many set bits can be formed by chance and are not looked for.
            foreach (var value in new[] { left, right, plain(left, right) }
                         .Where(value => ulong.PopCount(value) is > 8 and < 56))
                Assert.Null(run.FindForming(value));
        }
    }

    private static IEnumerable<(ulong Left, ulong Right)> Pairs()
    {
        foreach (var left in Edges)
        foreach (var right in Edges)
            yield return (left, right);

        for (var at = 0; at < Draws; at++) yield return (Draw(), Draw());
    }

    private static IEnumerable<(ulong Left, ulong Right)> SmallPairs()
    {
        for (var at = 0; at < Draws; at++)
        {
            var (left, right) = (Source.NextInt64(-5000, 5000), Source.NextInt64(1, 40));

            yield return (unchecked((ulong)left), (ulong)right);
            yield return (Draw(), unchecked((ulong)-right));
            yield return (Draw(), (ulong)right);
        }
    }

    private static ulong Draw()
    {
        return unchecked((ulong)Source.NextInt64(long.MinValue, long.MaxValue));
    }

    /// <summary>Represents one operation written over two coded values and run on them.</summary>
    private sealed class Run
    {
        private readonly ValueCode[] _codes;
        private readonly ulong[] _values;
        private readonly HashSet<ulong> _formed = [];
        private readonly List<ulong> _order = [];
        private MeaningProgram? _program;

        public Run(ulong left, ulong right)
        {
            _values = [left, right];

            // Values from one kind of location have the same code.
            var code = DrawCode();
            _codes = [code, Source.Next(3) == 0 ? code : DrawCode()];
        }

        public void Write(Action<MeaningTarget, MaskedArithmetic, MaskedWord, MaskedWord, ValueCode> body)
        {
            var target = new MeaningTarget();
            var word = WordMasks.Word;
            var routine = target.DeclareRoutine("masked", word, [word, word, word, word]);
            var received = target.Begin(routine);
            var masked = new MaskedArithmetic(target, () => DrawMask(target), held => held, Draw);
            body(
                target,
                masked,
                new MaskedWord(received[0], received[1], _codes[0]),
                new MaskedWord(received[2], received[3], _codes[1]),
                DrawCode());
            target.End();
            _program = target.Wrote(routine)!;
        }

        /// <summary>Writes an operation, runs it and returns the value of its result.</summary>
        public ulong Write(Func<MaskedArithmetic, MaskedWord, MaskedWord, ValueCode, MaskedWord> write)
        {
            var code = ValueCode.None;
            Write((target, masked, first, second, to) =>
            {
                var result = write(masked, first, second, to);
                code = result.Code;
                target.Return(target.Compute(MeaningEffect.Xor, WordMasks.Word, [result.Masked, result.Mask!]));
            });

            var answer = Answer();

            return code.Offsets ? unchecked(answer - code.Constant) : answer ^ code.Constant;
        }

        public ulong Answer()
        {
            Dictionary<MeaningValue, ulong> words = [];
            for (var at = 0; at < _values.Length; at++)
            {
                var (code, mask) = (_codes[at], Draw());
                var coded = code.Offsets ? unchecked(_values[at] + code.Constant) : _values[at] ^ code.Constant;
                words[_program!.Parameters[2 * at]] = coded ^ mask;
                words[_program.Parameters[2 * at + 1]] = mask;
            }

            // The last operation returns and the one before joins the result for the test.
            var last = 0UL;
            for (var at = 0; at < _program!.Operations.Count - 1; at++)
            {
                last = EmittedArithmetic.Computed(words, _program.Operations[at], at);
                words[_program.Operations[at].Result!] = last;
                if (at < _program.Operations.Count - 2) _formed.Add(last);
            }

            _formed.UnionWith(_program.Parameters.Select(parameter => words[parameter]));
            _order.AddRange(_program.Operations.SkipLast(2).Select(operation => words[operation.Result!]));

            return last;
        }

        /// <summary>Returns <c>null</c> if no formed words are the value or join to it.</summary>
        public string? FindForming(ulong value)
        {
            if (_formed.Contains(value)) return $"{value:X16} is formed";

            foreach (var word in _formed)
            foreach (var other in new[] { word ^ value, unchecked(word + value), unchecked(value - word) })
                if (_formed.Contains(other))
                    return $"{value:X16} joins from steps {_order.IndexOf(word)} and {_order.IndexOf(other)}";

            return null;
        }

        /// <summary>Writes a mask as an operation to put it among the formed words.</summary>
        private static MeaningValue DrawMask(MeaningTarget target)
        {
            return target.Compute(
                MeaningEffect.Xor,
                WordMasks.Word,
                [
                    target.Constant(WordMasks.Word, unchecked((long)Draw())),
                    target.Constant(WordMasks.Word, unchecked((long)Draw()))
                ]);
        }

        private static ValueCode DrawCode()
        {
            return new ValueCode(Draw(), Source.Next(2) == 0);
        }
    }
}
