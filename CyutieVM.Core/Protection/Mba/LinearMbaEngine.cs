// Port of the mixed boolean-arithmetic method from plzin/mba (https://github.com/plzin/mba). That project is
// dual-licensed MIT and Apache-2.0.

using System.Buffers.Binary;
using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Protection.Mba;

/// <summary>Generates linear MBA by solving a linear system over Z/2^64.</summary>
internal sealed class LinearMbaEngine
{
    private const int MaxBasisDraws = 24;

    private const int MaxCoefficientShift = 8;

    private readonly ulong _seed;

    public LinearMbaEngine(ulong seed)
    {
        _seed = seed;
    }

    /// <summary>Solves for coefficients whose weighted sum of the basis equals the target modulo 2^64.</summary>
    public static ulong[] Solve(bool[][] basisTruthTables, ulong[] targetTruthTable)
    {
        return Solve(basisTruthTables, targetTruthTable, 64);
    }

    public static ulong[] Solve(bool[][] basisTruthTables, ulong[] targetTruthTable, int width)
    {
        if (width is not (8 or 16 or 32 or 64))
            throw new ArgumentOutOfRangeException(
                nameof(width), width, "A linear system is solved at 8, 16, 32 or 64 bits.");

        var mask = LinearForm.Mask(width);
        var columnCount = basisTruthTables.Length;
        var rowCount = targetTruthTable.Length;
        for (var i = 0; i < columnCount; i++)
            if (basisTruthTables[i].Length != rowCount)
                throw new ArgumentException(
                    "Every basis truth table must have one entry per assignment to match the target's length.",
                    nameof(basisTruthTables));

        // Columns 0 to columnCount - 1 are the basis coefficients. Column columnCount is the target.
        var augmented = new ulong[rowCount, columnCount + 1];
        for (var row = 0; row < rowCount; row++)
        {
            for (var col = 0; col < columnCount; col++)
                augmented[row, col] = basisTruthTables[col][row] ? 1UL : 0UL;
            augmented[row, columnCount] = targetTruthTable[row] & mask;
        }

        var pivotRowOfColumn = new int[columnCount];
        Array.Fill(pivotRowOfColumn, -1);

        var rank = 0;
        for (var col = 0; col < columnCount && rank < rowCount; col++)
        {
            // The ring has zero divisors. Only the candidate with the fewest trailing zeros divides every other one.
            var bestRow = -1;
            var bestTrailingZeros = int.MaxValue;
            for (var r = rank; r < rowCount; r++)
            {
                var value = augmented[r, col] & mask;
                if (value == 0)
                    continue;
                var trailingZeros = ZMod64.TrailingZeros(value);
                if (trailingZeros < bestTrailingZeros)
                {
                    bestTrailingZeros = trailingZeros;
                    bestRow = r;
                }
            }

            if (bestRow == -1)
                continue; // A free variable stays 0.

            if (bestRow != rank)
                SwapRows(augmented, columnCount, bestRow, rank);

            // Multiply the row by the inverse of the odd part to make the pivot exactly 2^k.
            var pivotValue = augmented[rank, col];
            var odd = pivotValue >> bestTrailingZeros;
            var inverseOdd = ZMod64.Inverse(odd);
            for (var c = col; c <= columnCount; c++)
                augmented[rank, c] = unchecked(augmented[rank, c] * inverseOdd) & mask;

            for (var r = rank + 1; r < rowCount; r++)
            {
                var entry = augmented[r, col] & mask;
                if (entry == 0)
                    continue;

                // The shift is exact because the pivot has the fewest trailing zeros.
                var quotient = entry >> bestTrailingZeros;
                for (var c = col; c <= columnCount; c++)
                    augmented[r, c] = unchecked(augmented[r, c] - quotient * augmented[rank, c]) & mask;
            }

            pivotRowOfColumn[col] = rank;
            rank++;
        }

        for (var r = rank; r < rowCount; r++)
            if ((augmented[r, columnCount] & mask) != 0)
                throw new InvalidOperationException(
                    $"The linear system over Z/2^{width} has no solution: row {r} reduces to 0 == "
                    + $"{augmented[r, columnCount] & mask}.");

        var coefficients = new ulong[columnCount];
        for (var col = columnCount - 1; col >= 0; col--)
        {
            var row = pivotRowOfColumn[col];
            if (row == -1)
                continue; // A free variable stays 0.

            var remainder = augmented[row, columnCount] & mask;
            for (var c = col + 1; c < columnCount; c++)
                remainder = unchecked(remainder - augmented[row, c] * coefficients[c]) & mask;

            // The pivot is 2^k. It must divide the remainder and any lift of the quotient works.
            var pivotValue = augmented[row, col] & mask;
            var k = ZMod64.TrailingZeros(pivotValue);
            if (k > 0 && (remainder & ((1UL << k) - 1)) != 0)
                throw new InvalidOperationException(
                    $"The linear system over Z/2^{width} has no solution: column {col}'s pivot cannot "
                    + "divide its remainder.");

            coefficients[col] = (k == 0 ? remainder : remainder >> k) & mask;
        }

        return coefficients;
    }

    public EClassId? Rewrite(EGraph.EGraph graph, ENode node, ReadOnlySpan<byte> siteKey)
    {
        if (node.Children.Length != 2 || TargetTable(node.Op) is not { } target)
            return null;

        var x = node.Children[0];
        var y = node.Children[1];

        var stream = _seed;
        for (var i = 0; i + 8 <= siteKey.Length; i += 8)
            stream ^= BinaryPrimitives.ReadUInt64LittleEndian(siteKey[i..]);

        var random = new SeededRandom(stream);
        for (var attempt = 0; attempt < MaxBasisDraws; attempt++)
        {
            var basis = DrawBasis(random);
            ulong[] coefficients;
            try
            {
                coefficients = Solve([.. basis.Select(b => b.Table)], target);
            }
            catch (InvalidOperationException)
            {
                continue; // This basis cannot express the target. Try another.
            }

            if (!coefficients.All(IsAffordableCoefficient))
                continue;

            if (!Verify(basis, coefficients, target))
                continue;

            var sum = BuildCombination(graph, basis, coefficients, x, y);
            if (sum is { } built)
                return built;
        }

        return null;
    }

    private static readonly ulong[] Probe =
    [
        0, 1, unchecked((ulong)-1L), 2, 255, 256, unchecked((ulong)long.MinValue), long.MaxValue,
        0x0123456789ABCDEF, 0xFEDCBA9876543210, 1UL << 32, (1UL << 32) - 1
    ];

    private static bool HoldsOnProbes(
        List<BitwiseFunction> basis, ulong[] coefficients, LinearForm form, ulong mask)
    {
        // Two leaves of one class always have equal values.
        var paired = form.Leaves[0].Equals(form.Leaves[1]);

        foreach (var x in Probe)
        foreach (var y in Probe)
        {
            if (paired && x != y) continue;

            var left = x & mask;
            var right = y & mask;

            var sum = 0UL;
            for (var i = 0; i < basis.Count; i++)
                sum = unchecked(sum + coefficients[i] * basis[i].Apply(left, right));

            if ((sum & mask) != (form.Apply([left, right]) & mask)) return false;
        }

        return true;
    }

    private static void SwapRows(ulong[,] augmented, int columnCount, int a, int b)
    {
        for (var c = 0; c <= columnCount; c++)
            (augmented[a, c], augmented[b, c]) = (augmented[b, c], augmented[a, c]);
    }

    private static ulong[]? TargetTable(ENodeOp op)
    {
        return op switch
        {
            ENodeOp.Add => [0, 1, 1, 2],
            ENodeOp.Sub => [0, unchecked((ulong)-1L), 1, 0],
            ENodeOp.And => [0, 0, 0, 1],
            ENodeOp.Or => [0, 1, 1, 1],
            ENodeOp.Xor => [0, 1, 1, 0],
            _ => null
        };
    }

    private static bool IsAffordableCoefficient(ulong c)
    {
        if (c == 0) return true;
        return IsSmallPowerOfTwo(c) || IsSmallPowerOfTwo(unchecked(0UL - c));
    }

    private static bool IsSmallPowerOfTwo(ulong c)
    {
        return c != 0 && (c & (c - 1)) == 0 && ZMod64.TrailingZeros(c) <= MaxCoefficientShift;
    }

    private static List<BitwiseFunction> DrawBasis(SeededRandom random)
    {
        var size = 2 + random.Next(3);
        List<BitwiseFunction> basis = [];
        var guard = 0;
        var pool = BitwiseBasis.Functions;
        while (basis.Count < size && guard++ < 64)
        {
            var candidate = pool[random.Next(pool.Length)];
            if (basis.All(b => b.Name != candidate.Name))
                basis.Add(candidate);
        }

        return basis;
    }

    private static bool Verify(List<BitwiseFunction> basis, ulong[] coefficients, ulong[] target)
    {
        return Verify(basis, coefficients, target, ~0UL);
    }

    private static bool Verify(
        List<BitwiseFunction> basis, ulong[] coefficients, ulong[] target, ulong mask)
    {
        for (var row = 0; row < target.Length; row++)
        {
            var sum = 0UL;
            for (var i = 0; i < basis.Count; i++)
                if (basis[i].Table[row])
                    sum = unchecked(sum + coefficients[i]);
            if ((sum & mask) != (target[row] & mask))
                return false;
        }

        return true;
    }

    public EClassId? Rewrite(EGraph.EGraph graph, LinearForm form, ReadOnlySpan<byte> siteKey)
    {
        var mask = LinearForm.Mask(form.Width);
        var stream = _seed;
        for (var i = 0; i + 8 <= siteKey.Length; i += 8)
            stream ^= BinaryPrimitives.ReadUInt64LittleEndian(siteKey[i..]);

        var random = new SeededRandom(stream);
        for (var attempt = 0; attempt < MaxBasisDraws; attempt++)
        {
            var basis = DrawBasis(random);
            ulong[] coefficients;
            try
            {
                coefficients = Solve([.. basis.Select(b => b.Table)], form.Target, form.Width);
            }
            catch (InvalidOperationException)
            {
                continue; // This basis cannot express the target. Try another.
            }

            if (!coefficients.All(IsAffordableCoefficient)) continue;
            if (!Verify(basis, coefficients, form.Target, mask)) continue;

            // The solve matches only the truth table rows. Check full values too.
            if (!HoldsOnProbes(basis, coefficients, form, mask)) continue;

            if (BuildCombination(graph, basis, coefficients, form.Leaves[0], form.Leaves[1]) is { } built)
                return built;
        }

        return null;
    }

    private static EClassId? BuildCombination(EGraph.EGraph graph, List<BitwiseFunction> basis,
        ulong[] coefficients, EClassId x, EClassId y)
    {
        EClassId? sum = null;
        for (var i = 0; i < basis.Count; i++)
        {
            if (coefficients[i] == 0) continue;

            var term = basis[i].Build(graph, x, y);
            var scaled = Scale(graph, term, coefficients[i]);
            sum = sum is { } acc ? graph.Add(new ENode(ENodeOp.Add, [acc, scaled])) : scaled;
        }

        return sum;
    }

    private static EClassId Scale(EGraph.EGraph graph, EClassId term, ulong c)
    {
        var negative = !IsSmallPowerOfTwo(c);
        var magnitude = negative ? unchecked(0UL - c) : c;

        var scaled = term;
        var shift = ZMod64.TrailingZeros(magnitude);
        if (shift > 0)
            scaled = graph.Add(new ENode(ENodeOp.Shl, [scaled, graph.AddConst(Value.I64(shift))]));

        if (!negative)
            return scaled;

        var complement = graph.Add(new ENode(ENodeOp.Not, [scaled]));
        return graph.Add(new ENode(ENodeOp.Add, [complement, graph.AddConst(Value.I64(1))]));
    }
}
