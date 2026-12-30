using System.Buffers.Binary;
using System.Security.Cryptography;

namespace CyutieVM.Core.Vm;

/// <summary>Recovers the diversification seed of a program from the key material it contains.</summary>
public static class SeedRecovery
{
    private const byte LabelMask = 0x5C;

    private const int BuildKeyLength = 32;

    private static byte[] BuildKeyInfo =>
        Unpack(0x312A39352829253FUL, 0x3771383035293E73UL, 0x0000006D2A732539UL, 21);

    private static byte[] SeedInfo => Unpack(0x006D2A733839392FUL, 0UL, 0UL, 7);

    private static byte[] Unpack(ulong first, ulong second, ulong third, int length)
    {
        var label = new byte[length];
        for (var i = 0; i < length; i++)
        {
            var word = i < 8 ? first : i < 16 ? second : third;
            label[i] = (byte)((byte)(word >> (i % 8 * 8)) ^ LabelMask);
        }

        return label;
    }

    /// <summary>Recovers the diversification seed from a program's own portable key material.</summary>
    /// <param name="portable">
    ///     The material in the protected module. The mark comes first and its build secret follows.
    /// </param>
    /// <returns>The seed under which every diversified site was chosen.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="portable" /> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Occurs when the material is truncated or malformed.</exception>
    public static ulong DiversificationSeed(byte[] portable)
    {
#if VMGUARDS
            if (portable is null) throw new ArgumentNullException(nameof(portable));
#endif

        var markLength = MarkLength(portable);
#if VMGUARDS
            if (portable.Length < markLength + 4)
                throw new ArgumentException("The encoded material ends before its build secret.", nameof(portable));
#endif

        var secretLength = BinaryPrimitives.ReadInt32BigEndian(portable.AsSpan(markLength));
#if VMGUARDS
            if (secretLength < 0 || portable.Length != markLength + 4 + secretLength)
                throw new ArgumentException("The build secret's length does not match what follows it.",
                    nameof(portable));
#endif

        var buildKey = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            portable.AsSpan(markLength + 4, secretLength).ToArray(),
            BuildKeyLength,
            portable.AsSpan(0, markLength).ToArray(),
            BuildKeyInfo);

        var seed = HKDF.DeriveKey(HashAlgorithmName.SHA256, buildKey, 8, [], SeedInfo);
        return BinaryPrimitives.ReadUInt64LittleEndian(seed);
    }

    private static int MarkLength(byte[] portable)
    {
        var licensee = FieldLength(portable, 0);
        var nonce = FieldLength(portable, 4 + licensee);
        return 8 + licensee + nonce;
    }

    private static int FieldLength(byte[] portable, int offset)
    {
#if VMGUARDS
            if (portable.Length < offset + 4)
                throw new ArgumentException("A mark's encoding ends inside a length prefix.", nameof(portable));
#endif

        var length = BinaryPrimitives.ReadInt32BigEndian(portable.AsSpan(offset));
#if VMGUARDS
            if (length < 0 || portable.Length < offset + 4 + length)
                throw new ArgumentException("A mark's field runs past the end of its encoding.", nameof(portable));
#endif

        return length;
    }
}
