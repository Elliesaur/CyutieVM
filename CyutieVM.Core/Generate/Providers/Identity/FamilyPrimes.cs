using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Protection.Mba;

namespace CyutieVM.Core.Generate.Providers.Identity;

/// <summary>
///     Gives every group of types a small prime and every type a large prime. A type is the product of its primes and a
///     test asks whether one of them divides it.
/// </summary>
internal sealed class FamilyPrimes : ITypeTags
{
    /// <summary>The most types whose large primes stay below the prime that stands for no type.</summary>
    public const long MostTypes = 1L << 19;

    // A product stays this small to leave a range of limits that give the same answers.
    private const ulong ProductLimit = 1UL << 62;

    private const ulong LeastOwn = 1UL << 20;
    private const ulong LeastNothing = 1UL << 30;

    // Two primes this small are at most 336 apart. A search from the lower half of a window ends inside it.
    private const ulong Window = 1024;

    private const int LeastPool = 48;
    private const ulong FirstPooled = 5;

    private const ulong PoolStream = 1;
    private const ulong OwnStream = 2;
    private const ulong FillerStream = 3;
    private const ulong LimitStream = 4;
    private const ulong NothingStream = 5;

    private readonly TypeFamilies _families;
    private readonly ulong[] _primes;
    private readonly Dictionary<int, ulong> _products = [];
    private readonly ulong _seed;
    private readonly ulong _types;
    private readonly ulong _unit;
    private readonly ulong _inverse;
    private readonly ulong _nothing;

    public FamilyPrimes(TypeFamilies families, FormParameters parameters)
    {
        _families = families;
        _seed = (ulong)parameters.Number(TypesAsPrimesProvider.PrimeSeed);
        _types = (ulong)parameters.Number(Identities.TypeCount);
        _unit = (ulong)parameters.Number(TypesAsPrimesProvider.TagFactor);
        _inverse = ZMod64.Inverse(_unit);
        _nothing = NothingOf(parameters);
        _primes = Assign(families);
    }

    public string Print => _families.Print;

    /// <summary>Returns the prime an instance would store as zero. It divides no type.</summary>
    public static ulong NothingOf(FormParameters parameters)
    {
        var seed = (ulong)parameters.Number(TypesAsPrimesProvider.PrimeSeed);

        return PrimeFrom(LeastNothing + SeededRandom.Hash(seed, NothingStream, 0) % LeastNothing);
    }

    /// <summary>Returns the inverse of the product. The product times it is one.</summary>
    public long KeyOf(int type, int number)
    {
        return (long)ZMod64.Inverse(ProductOf(type, number));
    }

    public long TagFor(int type, int number)
    {
        return unchecked((long)((ProductOf(type, number) - _nothing) * _unit));
    }

    public TypeQuestion QuestionFor(int number)
    {
        return Dividing(OwnOf(number));
    }

    public TypeQuestion? QuestionFor(IReadOnlyList<int> types)
    {
        return _families.Find(types) is { } family && _primes[family] != 0 ? Dividing(_primes[family]) : null;
    }

    // The product of a multiple divided by the prime stays below the lowest limit. Any other value wraps past the
    // highest one.
    private TypeQuestion Dividing(ulong prime)
    {
        var least = ProductLimit / prime + 1;
        var most = ulong.MaxValue / prime + 1;
        var limit = least + SeededRandom.Hash(_seed, LimitStream, prime) % (most - least + 1);
        var divides = ZMod64.Inverse(prime);

        return new TypeQuestion(
            unchecked((long)(_inverse * divides)), unchecked((long)(_nothing * divides)), (long)limit);
    }

    // A group whose types have no room left gets no prime.
    private ulong[] Assign(TypeFamilies families)
    {
        var pool = PoolOf(Math.Max(LeastPool, 2 * families.Members.Count));
        new SeededRandom(_seed, PoolStream).Shuffle<ulong>(pool);

        var room = ProductLimit / (LeastOwn + (_types + 1) * Window);
        var primes = new ulong[families.Members.Count];
        for (var family = 0; family < primes.Length; family++)
        {
            var members = families.Members[family];
            var prime = pool[family];
            if (members.Any(type => _products.GetValueOrDefault(type, 1UL) > room / prime)) continue;

            primes[family] = prime;
            foreach (var type in members) _products[type] = _products.GetValueOrDefault(type, 1UL) * prime;
        }

        return primes;
    }

    private ulong ProductOf(int type, int number)
    {
        var product = _products.GetValueOrDefault(type, 1UL) * OwnOf(number);

        return product * FillerOf(number, Math.Min(ProductLimit / product, LeastOwn));
    }

    private ulong OwnOf(int number)
    {
        if (number < 0 || (ulong)number >= _types)
            throw new EmissionException(
                $"The Identity form '{TypesAsPrimesProvider.Name}' distinguishes {_types} types but {number} is not "
                + "one of them.");

        var drawn = SeededRandom.Hash(_seed, OwnStream, (ulong)number);
        var window = ((ulong)number * (_seed | 1UL) + (_seed >> 32)) % _types;

        return PrimeFrom(LeastOwn + window * Window + drawn % (Window / 2));
    }

    // The filler is smaller than any large prime. Only the small ones could divide it.
    private ulong FillerOf(int number, ulong below)
    {
        if (below <= FirstPooled) return 1;

        for (var attempt = 0UL;; attempt++)
        {
            var filler = SeededRandom.Hash(_seed ^ FillerStream, (ulong)number, attempt) % below | 1UL;
            if (filler < below && !_primes.Any(prime => prime != 0 && filler % prime == 0)) return filler;
        }
    }

    private static ulong[] PoolOf(int count)
    {
        var pool = new ulong[count];
        var from = FirstPooled;
        for (var at = 0; at < count; at++)
        {
            pool[at] = PrimeFrom(from);
            from = pool[at] + 1;
        }

        return pool;
    }

    private static ulong PrimeFrom(ulong from)
    {
        var candidate = from | 1UL;
        while (!IsPrime(candidate)) candidate += 2;

        return candidate;
    }

    private static bool IsPrime(ulong odd)
    {
        for (var divisor = 3UL; divisor * divisor <= odd; divisor += 2)
            if (odd % divisor == 0)
                return false;

        return odd > 1;
    }
}
