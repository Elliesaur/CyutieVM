using System.Buffers.Binary;
using System.IO.Hashing;
using System.Runtime.InteropServices;

namespace CyutieVM.Core.Crypto.Primitives;

internal sealed class SeededRandom
{
    private readonly ulong _seed;

    private ulong _counter;

    internal SeededRandom(ulong seed)
    {
        _seed = seed;
    }

    internal SeededRandom(ulong seed, ulong stream)
        : this(Hash(seed, stream))
    {
    }

    internal ulong NextUInt64()
    {
        return Hash(_seed, _counter++);
    }

    internal int Next(int maxExclusive)
    {
        if (maxExclusive <= 0) throw new ArgumentOutOfRangeException(nameof(maxExclusive));

        return (int)(NextUInt64() % (ulong)maxExclusive);
    }

    internal bool NextBoolean()
    {
        return (NextUInt64() & 1) != 0;
    }

    internal void Shuffle<T>(Span<T> items)
    {
        for (var i = items.Length - 1; i > 0; i--)
        {
            var j = Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }

    internal static ulong Hash(ulong seed, ulong value)
    {
        Span<byte> buffer = stackalloc byte[sizeof(ulong)];
        BinaryPrimitives.WriteUInt64LittleEndian(buffer, value);

        return XxHash3.HashToUInt64(buffer, unchecked((long)seed));
    }

    internal static ulong Hash(ulong seed, ulong first, ulong second)
    {
        Span<byte> buffer = stackalloc byte[2 * sizeof(ulong)];
        BinaryPrimitives.WriteUInt64LittleEndian(buffer, first);
        BinaryPrimitives.WriteUInt64LittleEndian(buffer[sizeof(ulong)..], second);

        return XxHash3.HashToUInt64(buffer, unchecked((long)seed));
    }

    internal static ulong Hash(ulong seed, string text)
    {
        return XxHash3.HashToUInt64(MemoryMarshal.AsBytes(text.AsSpan()), unchecked((long)seed));
    }
}
