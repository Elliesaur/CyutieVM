using System.Buffers.Binary;
using System.Numerics;
using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Protection.Mba;

/// <summary>Represents an expression over runtime values whose result is constant.</summary>
internal sealed class NonlinearIdentity
{
    public enum Shape
    {
        /// <summary><c>x * (x + 1)</c> is even. Its low bit is zero.</summary>
        ConsecutiveIsEven,

        /// <summary><c>x * (x - 1)</c> is even. Its low bit is zero.</summary>
        PredecessorIsEven,

        /// <summary><c>(x | 1) * (y | 1)</c> is odd. Its low bit is one.</summary>
        OddTimesOddIsOdd,

        /// <summary>
        ///     <c>x * (x + 1) * (x + 2) * (x + 3)</c> is divisible by eight. Its three low bits are zero.
        /// </summary>
        FourConsecutiveDivideByEight,

        /// <summary>
        ///     A chosen coefficient times a run of consecutive values from a chosen offset. A run of <c>k</c> values is
        ///     divisible by <c>k!</c>. The low bits up to the power of two in <c>k!</c> are zero.
        /// </summary>
        ChosenRunOfConsecutive,

        /// <summary><c>(x | p) * (y | q)</c> is odd for chosen odd constants. Its low bit is one.</summary>
        ChosenOddProduct,

        /// <summary>
        ///     <c>(2x + d)</c> squared for a chosen odd <c>d</c> is one more than a multiple of eight. Its three low
        ///     bits give one.
        /// </summary>
        ChosenOddSquare
    }

    public enum Successor
    {
        Plain,

        CarrySplit,

        Complement
    }

    public enum Mask
    {
        Plain,

        ShiftPair
    }

    private const int LongestRun = 8;

    private const int ChosenKeyBytes = 32;

    private readonly ulong _through;
    private readonly int _run;
    private readonly ulong _offset;
    private readonly ulong _coefficient;
    private readonly ulong _second;

    private NonlinearIdentity(Shape form, Successor successor, Mask masking, ulong through)
    {
        Form = form;
        SuccessorForm = successor;
        MaskForm = masking;
        _through = through;
    }

    private NonlinearIdentity(
        Shape form,
        Successor successor,
        Mask masking,
        ulong through,
        int run,
        ulong offset,
        ulong coefficient,
        ulong second)
        : this(form, successor, masking, through)
    {
        _run = run;
        _offset = offset;
        _coefficient = coefficient;
        _second = second;
    }

    public Shape Form { get; }

    public Successor SuccessorForm { get; }

    public Mask MaskForm { get; }

    public ulong ConstantValue => Form is Shape.OddTimesOddIsOdd or Shape.ChosenOddProduct or Shape.ChosenOddSquare
        ? 1UL
        : 0UL;

    /// <summary>Gets the mask applied to the product.</summary>
    public ulong Through => _through;

    public static NonlinearIdentity Draw(ReadOnlySpan<byte> key)
    {
        if (key.Length < 8) throw new ArgumentException("The key must be at least eight bytes.", nameof(key));

        var chosen = BinaryPrimitives.ReadUInt64LittleEndian(key);
        var form = (Shape)(int)(chosen % 4);
        var successor = (Successor)(int)(chosen / 4 % 3);
        var masking = (Mask)(int)(chosen / 12 % 2);

        return new NonlinearIdentity(form, successor, masking, form == Shape.FourConsecutiveDivideByEight ? 7UL : 1UL);
    }

    /// <summary>Chooses an identity whose constants are derived from the key of a site.</summary>
    public static NonlinearIdentity Choose(ReadOnlySpan<byte> key)
    {
        if (key.Length < ChosenKeyBytes)
            throw new ArgumentException("The key must be at least 32 bytes.", nameof(key));

        var state = 0UL;
        for (var at = 0; at < ChosenKeyBytes / 8; at++)
            state = ulong.RotateLeft(state, 13) ^ BinaryPrimitives.ReadUInt64LittleEndian(key[(at * 8)..]);

        var random = new SeededRandom(state);
        var chosen = random.NextUInt64();
        var form = (Shape)((int)Shape.ChosenRunOfConsecutive + (int)(chosen % 3));
        var successor = (Successor)(int)(chosen / 3 % 3);
        var masking = (Mask)(int)(chosen / 9 % 2);
        var offset = random.NextUInt64();
        var coefficient = random.NextUInt64();
        var second = random.NextUInt64();

        if (form == Shape.ChosenOddProduct)
            return new NonlinearIdentity(form, successor, masking, 1UL, 0, offset | 1UL, 0, second | 1UL);

        if (form == Shape.ChosenOddSquare)
            return new NonlinearIdentity(form, successor, masking, 7UL, 0, offset | 1UL, 0, 0);

        var run = 2 + (int)(chosen / 18 % (LongestRun - 1));
        var cleared = 0;
        for (var value = 2; value <= run; value++) cleared += BitOperations.TrailingZeroCount(value);

        return new NonlinearIdentity(form, successor, masking, (1UL << cleared) - 1UL, run, offset, coefficient | 1UL, 0);
    }

    public ulong Evaluate(ulong x, ulong y)
    {
        var product = Form switch
        {
            Shape.ConsecutiveIsEven => unchecked(x * Next(x)),
            Shape.PredecessorIsEven => unchecked(x * (x - 1)),
            Shape.OddTimesOddIsOdd => unchecked((x | 1) * (y | 1)),
            Shape.ChosenRunOfConsecutive => Run(x),
            Shape.ChosenOddProduct => unchecked((x | _offset) * (y | _second)),
            Shape.ChosenOddSquare => Square(unchecked((x << 1) + _offset)),
            _ => unchecked(x * Next(x) * Next(Next(x)) * Next(Next(Next(x))))
        };

        return Low(product);
    }

    public EClassId Build(EGraph.EGraph graph)
    {
        return Build(
            graph,
            graph.Add(new ENode(ENodeOp.Param, [], aux: 0)),
            graph.Add(new ENode(ENodeOp.Param, [], aux: 1)));
    }

    public EClassId Build(EGraph.EGraph graph, EClassId x, EClassId y)
    {
        var product = Form switch
        {
            Shape.ConsecutiveIsEven => Of(graph, ENodeOp.Mul, x, Next(graph, x)),
            Shape.PredecessorIsEven => Of(graph, ENodeOp.Mul, x, Of(graph, ENodeOp.Sub, x, Word(graph, 1))),
            Shape.OddTimesOddIsOdd => Of(graph, ENodeOp.Mul, Odd(graph, x), Odd(graph, y)),
            Shape.ChosenRunOfConsecutive => Of(
                graph,
                ENodeOp.Mul,
                Word(graph, unchecked((long)_coefficient)),
                Consecutive(graph, Of(graph, ENodeOp.Add, x, Word(graph, unchecked((long)_offset))), _run)),
            Shape.ChosenOddProduct => Of(
                graph,
                ENodeOp.Mul,
                Of(graph, ENodeOp.Or, x, Word(graph, unchecked((long)_offset))),
                Of(graph, ENodeOp.Or, y, Word(graph, unchecked((long)_second)))),
            Shape.ChosenOddSquare => Square(graph, x),
            _ => Consecutive(graph, x, 4)
        };

        return Low(graph, product);
    }

    private EClassId Consecutive(EGraph.EGraph graph, EClassId first, int count)
    {
        var product = first;
        var value = first;
        for (var step = 1; step < count; step++)
        {
            value = Next(graph, value);
            product = Of(graph, ENodeOp.Mul, product, value);
        }

        return product;
    }

    private EClassId Square(EGraph.EGraph graph, EClassId x)
    {
        var odd = Of(
            graph, ENodeOp.Add, Of(graph, ENodeOp.Shl, x, Word(graph, 1)), Word(graph, unchecked((long)_offset)));

        return Of(graph, ENodeOp.Mul, odd, odd);
    }

    private EClassId Next(EGraph.EGraph graph, EClassId value)
    {
        switch (SuccessorForm)
        {
            case Successor.Plain:
                return Of(graph, ENodeOp.Add, value, Word(graph, 1));

            case Successor.CarrySplit:
                var flipped = Of(graph, ENodeOp.Xor, value, Word(graph, 1));
                var carried = Of(graph, ENodeOp.And, value, Word(graph, 1));
                return Of(graph, ENodeOp.Add, flipped, Of(graph, ENodeOp.Mul, Word(graph, 2), carried));

            default:
                return Of(graph, ENodeOp.Sub, Word(graph, 0), Of(graph, ENodeOp.Not, value));
        }
    }

    private EClassId Low(EGraph.EGraph graph, EClassId value)
    {
        if (MaskForm == Mask.Plain) return Of(graph, ENodeOp.And, value, Word(graph, unchecked((long)Through)));

        var width = Word(graph, BitOperations.PopCount(Through));
        var cleared = Of(graph, ENodeOp.Shl, Of(graph, ENodeOp.Shr, value, width), width);

        return Of(graph, ENodeOp.Sub, value, cleared);
    }

    private static EClassId Odd(EGraph.EGraph graph, EClassId value)
    {
        return Of(graph, ENodeOp.Or, value, Word(graph, 1));
    }

    private static EClassId Of(EGraph.EGraph graph, ENodeOp op, EClassId left, EClassId right)
    {
        return graph.Add(new ENode(op, [left, right]));
    }

    private static EClassId Of(EGraph.EGraph graph, ENodeOp op, EClassId only)
    {
        return graph.Add(new ENode(op, [only]));
    }

    private static EClassId Word(EGraph.EGraph graph, long value)
    {
        return graph.AddConst(Value.I64(value));
    }

    private ulong Run(ulong x)
    {
        var value = unchecked(x + _offset);
        var product = value;
        for (var step = 1; step < _run; step++)
        {
            value = Next(value);
            product = unchecked(product * value);
        }

        return unchecked(product * _coefficient);
    }

    private static ulong Square(ulong value)
    {
        return unchecked(value * value);
    }

    private ulong Next(ulong value)
    {
        return SuccessorForm switch
        {
            Successor.Plain => unchecked(value + 1),
            Successor.CarrySplit => unchecked((value ^ 1UL) + (2UL * (value & 1UL))),
            _ => unchecked(0UL - ~value)
        };
    }

    private ulong Low(ulong value)
    {
        if (MaskForm == Mask.Plain) return value & Through;

        var width = BitOperations.PopCount(Through);

        return unchecked(value - ((value >> width) << width));
    }
}
