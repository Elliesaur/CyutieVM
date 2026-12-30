using System.Buffers.Binary;
using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.EGraph;

namespace CyutieVM.Core.Protection.Mba;

/// <summary>Represents a combination of bitwise functions that evaluates to zero for every input.</summary>
internal sealed class ZeroIdentity
{
    private const int MostDraws = 32;

    private const int SmallestBasis = 2;

    private const int LargestBasis = 3;

    private readonly (ulong Coefficient, BitwiseFunction Function)[] _terms;

    private ZeroIdentity((ulong Coefficient, BitwiseFunction Function)[] terms)
    {
        _terms = terms;
    }

    public IReadOnlyList<(ulong Coefficient, BitwiseFunction Function)> Terms => _terms;

    public static ZeroIdentity? Draw(ReadOnlySpan<byte> key)
    {
        return Draw(key, BitwiseBasis.Functions, null);
    }

    public static ZeroIdentity? Draw(
        ReadOnlySpan<byte> key, IReadOnlyList<BitwiseFunction> pool, Func<ulong, bool>? affordable)
    {
        if (pool.Count < 3) return null;

        var random = new SeededRandom(key.Length >= 8 ? BinaryPrimitives.ReadUInt64LittleEndian(key) : 0);

        for (var attempt = 0; attempt < MostDraws; attempt++)
        {
            var target = pool[random.Next(pool.Count)];
            var basis = DrawBasis(random, target, pool);
            if (basis.Count == 0) continue;

            ulong[] coefficients;
            try
            {
                coefficients = LinearMbaEngine.Solve(
                    [.. basis.Select(b => b.Table)], Column(target));
            }
            catch (InvalidOperationException)
            {
                continue;
            }

            if (affordable is not null && !Array.TrueForAll(coefficients, c => affordable(c))) continue;

            var terms = new (ulong, BitwiseFunction)[basis.Count + 1];
            for (var i = 0; i < basis.Count; i++) terms[i] = (coefficients[i], basis[i]);
            terms[basis.Count] = (unchecked(0UL - 1UL), target);

            var identity = new ZeroIdentity(terms);
            if (identity.IsZeroEverywhere()) return identity;
        }

        return null;
    }

    /// <summary>
    ///     Enumerates every identity over a pool in a fixed order. A <c>null</c> predicate accepts every coefficient.
    /// </summary>
    public static IReadOnlyList<ZeroIdentity> Enumerate(
        IReadOnlyList<BitwiseFunction> pool, Func<ulong, bool>? affordable)
    {
        List<ZeroIdentity> found = [];
        for (var t = 0; t < pool.Count; t++)
        {
            var target = pool[t];
            List<BitwiseFunction> rest = [];
            for (var i = 0; i < pool.Count; i++)
                if (i != t)
                    rest.Add(pool[i]);

            foreach (var basis in Subsets(rest, SmallestBasis, LargestBasis))
            {
                ulong[] coefficients;
                try
                {
                    coefficients = LinearMbaEngine.Solve([.. basis.Select(b => b.Table)], Column(target));
                }
                catch (InvalidOperationException)
                {
                    continue;
                }

                if (affordable is not null && !Array.TrueForAll(coefficients, c => affordable(c))) continue;

                var terms = new (ulong, BitwiseFunction)[basis.Count + 1];
                for (var i = 0; i < basis.Count; i++) terms[i] = (coefficients[i], basis[i]);
                terms[basis.Count] = (unchecked(0UL - 1UL), target);

                var identity = new ZeroIdentity(terms);
                if (identity.IsZeroEverywhere()) found.Add(identity);
            }
        }

        return found;
    }

    private static IEnumerable<List<BitwiseFunction>> Subsets(
        List<BitwiseFunction> pool, int smallest, int largest)
    {
        for (var size = smallest; size <= largest; size++)
        {
            var indices = new int[size];
            for (var i = 0; i < size; i++) indices[i] = i;

            while (indices[0] <= pool.Count - size)
            {
                yield return [.. indices.Select(i => pool[i])];

                var at = size - 1;
                while (at >= 0 && indices[at] == pool.Count - size + at) at--;
                if (at < 0) break;

                indices[at]++;
                for (var i = at + 1; i < size; i++) indices[i] = indices[i - 1] + 1;
            }
        }
    }

    public EClassId Build(EGraph.EGraph graph, EClassId x, EClassId y, int expanded)
    {
        EClassId? sum = null;
        for (var i = 0; i < _terms.Length; i++)
        {
            var (coefficient, function) = _terms[i];
            var value = function.Build(graph, x, y);
            var scale = graph.AddConst(Values.Value.I64(unchecked((long)coefficient)));
            var term = i == expanded ? Expand(graph, value, scale) : Of(graph, ENodeOp.Mul, value, scale);

            sum = sum is { } running ? Of(graph, ENodeOp.Add, running, term) : term;
        }

        return sum ?? graph.AddConst(Values.Value.I64(0));
    }

    private static EClassId Expand(EGraph.EGraph graph, EClassId value, EClassId scale)
    {
        var both = Of(graph, ENodeOp.Mul,
            Of(graph, ENodeOp.And, value, scale),
            Of(graph, ENodeOp.Or, value, scale));

        var either = Of(graph, ENodeOp.Mul,
            Of(graph, ENodeOp.And, value, Not(graph, scale)),
            Of(graph, ENodeOp.And, Not(graph, value), scale));

        return Of(graph, ENodeOp.Add, both, either);
    }

    private static EClassId Of(EGraph.EGraph graph, ENodeOp op, EClassId left, EClassId right)
    {
        return graph.Add(new ENode(op, [left, right]));
    }

    private static EClassId Not(EGraph.EGraph graph, EClassId value)
    {
        return graph.Add(new ENode(ENodeOp.Not, [value]));
    }

    public ulong Evaluate(ulong x, ulong y)
    {
        var sum = 0UL;
        foreach (var (coefficient, function) in _terms)
            sum = unchecked(sum + coefficient * function.Apply(x, y));

        return sum;
    }

    public bool IsZeroEverywhere()
    {
        for (var row = 0; row < 4; row++)
        {
            var sum = 0UL;
            foreach (var (coefficient, function) in _terms)
                if (function.Table[row])
                    sum = unchecked(sum + coefficient);

            if (sum != 0) return false;
        }

        return true;
    }

    private static ulong[] Column(BitwiseFunction target)
    {
        var column = new ulong[4];
        for (var row = 0; row < 4; row++) column[row] = target.Table[row] ? 1UL : 0UL;

        return column;
    }

    private static List<BitwiseFunction> DrawBasis(
        SeededRandom random, BitwiseFunction target, IReadOnlyList<BitwiseFunction> pool)
    {
        var size = 2 + random.Next(3);
        List<BitwiseFunction> basis = [];

        var guard = 0;
        while (basis.Count < size && guard++ < 64)
        {
            var candidate = pool[random.Next(pool.Count)];
            if (candidate.Name != target.Name && basis.TrueForAll(b => b.Name != candidate.Name))
                basis.Add(candidate);
        }

        return basis;
    }
}
