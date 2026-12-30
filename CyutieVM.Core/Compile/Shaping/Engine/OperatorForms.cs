using System.Numerics;
using CyutieVM.Core.Generate.Emit.Analysis;
using CyutieVM.Core.Protection.Mba;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Chooses expressions that use other operators to compute what one operator computes.</summary>
internal static class OperatorForms
{
    private const int MostNodes = 32;

    private const int MostNonlinearNodes = 56;

    private const int ProofDraws = 8;

    private const int MostLinearNodes = 9;

    private const int MostShift = 8;

    private const int BasisDraws = 24;

    private const int FormDraws = 6;

    private static readonly (ulong First, ulong Second)[] Words =
    [
        (0UL, 0UL),
        (1UL, 0UL),
        (0UL, 1UL),
        (ulong.MaxValue, 1UL),
        (1UL, ulong.MaxValue),
        (0x8000_0000_0000_0000UL, 0x8000_0000_0000_0000UL),
        (0xFFFF_FFFFUL, 0x8000_0000UL),
        (0x7FFF_FFFFUL, 0x7FFF_FFFFUL),
        (0xDEAD_BEEF_CAFE_F00DUL, 0x0123_4567_89AB_CDEFUL),
        (0xA5A5_A5A5_5A5A_5A5AUL, 0x0F0F_F0F0_3C3C_C3C3UL),
        (0x0000_0001_0000_0001UL, 0xFFFF_FFFF_0000_0000UL),
        (0x1234_5678UL, 0x9ABC_DEF0UL)
    ];

    public static ulong MaskOf(StackWidth width)
    {
        return width is StackWidth.Wide ? ulong.MaxValue : 0xFFFF_FFFFUL;
    }

    public static MbaNode Plain(MbaOp op, MbaNode x, MbaNode y)
    {
        return op is MbaOp.Not ? MbaNode.Unary(MbaOp.Not, x) : MbaNode.Binary(op, x, y);
    }

    public static MbaNode? Draw(MbaOp op, MbaNode x, MbaNode y, StackWidth width, Random draw, RewriteTally tally)
    {
        return Draw(op, x, y, width, draw, 0, null, true, tally);
    }

    /// <summary>Returns <c>null</c> if no form passes its evaluation.</summary>
    public static MbaNode? Draw(
        MbaOp op,
        MbaNode x,
        MbaNode y,
        StackWidth width,
        Random draw,
        int nonlinearPercent,
        KeyedWords? keys,
        bool linear,
        RewriteTally tally)
    {
        if (!linear && keys is null) return null;

        var plain = Plain(op, x, y);
        for (var attempt = 0; attempt < FormDraws; attempt++)
        {
            var nonlinear = keys is not null && (!linear || draw.Next(100) < nonlinearPercent);
            var form = nonlinear ? Nonlinear(op, x, y, draw, keys!) : Combination(op, x, y, MostLinearNodes, draw);
            if (form is null || form.Size > (nonlinear ? MostNonlinearNodes : MostNodes)) continue;
            if (nonlinear && !form.ReadsKey) continue;

            if (!Agrees(form, plain, width, Proof(draw)))
            {
                tally.Refuse(form.Nonlinear);

                continue;
            }

            tally.Prove(form);

            return form;
        }

        return null;
    }

    private static bool Agrees(MbaNode form, MbaNode plain, StackWidth width)
    {
        return Agrees(form, plain, width, Words);
    }

    private static bool Agrees(
        MbaNode form, MbaNode plain, StackWidth width, IReadOnlyList<(ulong First, ulong Second)> words)
    {
        var mask = MaskOf(width);
        foreach (var (first, second) in words)
            if (form.Evaluate(first, second, mask) != plain.Evaluate(first, second, mask))
                return false;

        return true;
    }

    private static List<(ulong First, ulong Second)> Proof(Random draw)
    {
        List<(ulong First, ulong Second)> words = [.. Words];
        for (var at = 0; at < ProofDraws; at++)
            words.Add((unchecked((ulong)draw.NextInt64()), unchecked((ulong)draw.NextInt64())));

        return words;
    }

    private static MbaNode? Combination(MbaOp op, MbaNode x, MbaNode y, int most, Random draw)
    {
        if (Line(TargetOf(op), draw) is not { } line) return null;

        MbaNode? sum = null;
        foreach (var (function, coefficient) in line)
        {
            var term = ScaleTerm(Function(function, x, y), coefficient);
            sum = sum is null ? TermNode(term) : JoinTerm(sum, term);
        }

        return sum is not null && sum.Size <= most && Agrees(sum, Plain(op, x, y), StackWidth.Wide) ? sum : null;
    }

    private static List<(BitwiseFunction Function, ulong Coefficient)>? Line(ulong[] target, Random draw)
    {
        for (var attempt = 0; attempt < BasisDraws; attempt++)
        {
            var basis = Basis(draw);
            ulong[] coefficients;
            try
            {
                coefficients = LinearMbaEngine.Solve([.. basis.Select(function => function.Table)], target);
            }
            catch (InvalidOperationException)
            {
                continue;
            }

            if (!coefficients.All(Affordable) || coefficients.Count(coefficient => coefficient != 0) < 2) continue;

            List<(BitwiseFunction Function, ulong Coefficient)> line = [];
            for (var at = 0; at < basis.Count; at++)
                if (coefficients[at] != 0)
                    line.Add((basis[at], coefficients[at]));

            return line;
        }

        return null;
    }

    private static MbaNode? Nonlinear(MbaOp op, MbaNode x, MbaNode y, Random draw, KeyedWords keys)
    {
        if (Line(TargetOf(op), draw) is not { } line) return null;

        List<(MbaNode Node, bool Negative)> terms = [];
        foreach (var (function, coefficient) in line)
            terms.Add(ScaleTerm(Function(function, x, y), coefficient));

        var zero = Zero(keys, draw);
        var product = Bitwise(x, y, draw);
        terms.Add((draw.Next(2) == 0 ? Product(zero, product) : Product(product, zero), draw.Next(2) == 0));

        for (var at = 0; at < terms.Count - 1; at++)
        {
            var other = at + draw.Next(terms.Count - at);
            (terms[at], terms[other]) = (terms[other], terms[at]);
        }

        var sum = TermNode(terms[0]);
        for (var at = 1; at < terms.Count; at++) sum = JoinTerm(sum, terms[at]);

        return sum;
    }

    private static MbaNode Zero(KeyedWords keys, Random draw)
    {
        var first = MbaNode.Key(0, keys.First.Value);
        var second = MbaNode.Key(1, keys.Second.Value);
        switch (draw.Next(3))
        {
            case 0:
                return Xor(Xor(first, second), MbaNode.Number(unchecked((long)(keys.First.Value ^ keys.Second.Value))));

            case 1:
                return MbaNode.Binary(
                    MbaOp.Subtract,
                    MbaNode.Binary(MbaOp.Subtract, first, second),
                    MbaNode.Number(unchecked((long)(keys.First.Value - keys.Second.Value))));

            default:
                return Product(
                    Xor(Xor(first, second), MbaNode.Number(unchecked((long)(keys.First.Value ^ keys.Second.Value)))),
                    MbaNode.Number(draw.NextInt64() | 1));
        }
    }

    private static MbaNode Bitwise(MbaNode x, MbaNode y, Random draw)
    {
        var left = Function(Independent(draw), x, y);
        var right = Function(Independent(draw), x, y);
        if (draw.Next(2) == 0) return Product(left, right);

        var op = draw.Next(3) switch { 0 => MbaOp.Xor, 1 => MbaOp.Or, _ => MbaOp.And };

        return Product(left, MbaNode.Binary(op, right, Function(Independent(draw), x, y)));
    }

    private static BitwiseFunction Independent(Random draw)
    {
        BitwiseFunction function;
        do
        {
            function = BitwiseBasis.Functions[draw.Next(BitwiseBasis.Functions.Length)];
        } while (function.Name == "~0");

        return function;
    }

    private static List<BitwiseFunction> Basis(Random draw)
    {
        var size = 2 + draw.Next(3);
        List<BitwiseFunction> basis = [];
        while (basis.Count < size)
        {
            var candidate = BitwiseBasis.Functions[draw.Next(BitwiseBasis.Functions.Length)];
            if (!basis.Contains(candidate)) basis.Add(candidate);
        }

        return basis;
    }

    private static ulong[] TargetOf(MbaOp op)
    {
        return op switch
        {
            MbaOp.Add => [0, 1, 1, 2],
            MbaOp.Subtract => [0, ulong.MaxValue, 1, 0],
            MbaOp.Xor => [0, 1, 1, 0],
            MbaOp.And => [0, 0, 0, 1],
            MbaOp.Or => [0, 1, 1, 1],
            MbaOp.Not => [1, 1, 0, 0],
            _ => throw new ArgumentOutOfRangeException(nameof(op), op, "No target is defined for this operator.")
        };
    }

    private static bool Affordable(ulong coefficient)
    {
        return coefficient == 0 || Shifts(coefficient) || Shifts(unchecked(0UL - coefficient));
    }

    private static bool Shifts(ulong coefficient)
    {
        return coefficient != 0 && (coefficient & (coefficient - 1)) == 0
               && BitOperations.TrailingZeroCount(coefficient) <= MostShift;
    }

    private static (MbaNode Node, bool Negative) ScaleTerm(MbaNode function, ulong coefficient)
    {
        var negative = !Shifts(coefficient);
        var magnitude = negative ? unchecked(0UL - coefficient) : coefficient;
        var shift = BitOperations.TrailingZeroCount(magnitude);

        return (shift == 0 ? function : MbaNode.Binary(MbaOp.ShiftLeft, function, MbaNode.Number(shift)), negative);
    }

    private static MbaNode TermNode((MbaNode Node, bool Negative) term)
    {
        return term.Negative ? MbaNode.Unary(MbaOp.Negate, term.Node) : term.Node;
    }

    private static MbaNode JoinTerm(MbaNode sum, (MbaNode Node, bool Negative) term)
    {
        return MbaNode.Binary(term.Negative ? MbaOp.Subtract : MbaOp.Add, sum, term.Node);
    }

    private static MbaNode Function(BitwiseFunction function, MbaNode x, MbaNode y)
    {
        return function.Name switch
        {
            "x" => x,
            "y" => y,
            "x&y" => And(x, y),
            "x|y" => Or(x, y),
            "x^y" => Xor(x, y),
            "~x&y" => And(Not(x), y),
            "x&~y" => And(x, Not(y)),
            "~(x|y)" => Not(Or(x, y)),
            "~(x&y)" => Not(And(x, y)),
            "~(x^y)" => Not(Xor(x, y)),
            "~x" => Not(x),
            "~y" => Not(y),
            "~0" => MbaNode.Number(-1),
            _ => throw new InvalidOperationException($"No expression is defined for the basis function {function.Name}.")
        };
    }

    private static MbaNode Product(MbaNode left, MbaNode right)
    {
        return MbaNode.Binary(MbaOp.Multiply, left, right);
    }

    private static MbaNode And(MbaNode left, MbaNode right)
    {
        return MbaNode.Binary(MbaOp.And, left, right);
    }

    private static MbaNode Or(MbaNode left, MbaNode right)
    {
        return MbaNode.Binary(MbaOp.Or, left, right);
    }

    private static MbaNode Xor(MbaNode left, MbaNode right)
    {
        return MbaNode.Binary(MbaOp.Xor, left, right);
    }

    private static MbaNode Not(MbaNode operand)
    {
        return MbaNode.Unary(MbaOp.Not, operand);
    }
}
