namespace CyutieVM.Core.Vm.Crypto;

/// <summary>Computes the RFC 7693 BLAKE2s-256 digest of a message.</summary>
public static class Blake2s
{
    /// <summary>How many bytes the digest is.</summary>
    public const int DigestBytes = 32;

    /// <summary>How many words of memory a digest works in.</summary>
    public const int WorkWords = WorkingAt + BlockWords;

    private const int BlockBytes = 64;

    private const int BlockWords = 16;

    private const int StateWords = 8;

    /// <summary>The words of the message follow the state.</summary>
    private const int MessageAt = StateWords;

    private const int WorkingAt = MessageAt + BlockWords;

    private const int Rounds = 10;

    private static readonly uint[] Iv =
    [
        0x6A09E667, 0xBB67AE85, 0x3C6EF372, 0xA54FF53A,
        0x510E527F, 0x9B05688C, 0x1F83D9AB, 0x5BE0CD19
    ];

    /// <summary>The four working state words read by each of a round's eight mixes.</summary>
    private static readonly byte[] Lanes =
    [
        0, 4, 8, 12, 1, 5, 9, 13, 2, 6, 10, 14, 3, 7, 11, 15,
        0, 5, 10, 15, 1, 6, 11, 12, 2, 7, 8, 13, 3, 4, 9, 14
    ];

    private static readonly byte[][] Sigma =
    [
        [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15],
        [14, 10, 4, 8, 9, 15, 13, 6, 1, 12, 0, 2, 11, 7, 5, 3],
        [11, 8, 12, 0, 5, 2, 15, 13, 10, 14, 3, 6, 7, 1, 9, 4],
        [7, 9, 3, 1, 13, 12, 11, 14, 2, 6, 5, 10, 4, 0, 15, 8],
        [9, 0, 5, 7, 2, 4, 10, 15, 14, 1, 11, 12, 6, 8, 3, 13],
        [2, 12, 6, 10, 0, 11, 8, 3, 4, 13, 7, 5, 15, 14, 1, 9],
        [12, 5, 1, 15, 14, 13, 4, 10, 0, 7, 6, 3, 9, 2, 8, 11],
        [13, 11, 7, 14, 12, 1, 3, 9, 5, 0, 15, 4, 8, 6, 2, 10],
        [6, 15, 14, 9, 11, 3, 0, 8, 12, 2, 13, 7, 1, 4, 10, 5],
        [10, 2, 8, 4, 7, 6, 1, 5, 15, 11, 9, 14, 3, 12, 13, 0]
    ];

    /// <summary>Computes the digest of a message.</summary>
    /// <param name="message">The bytes to digest.</param>
    /// <returns>The thirty two byte digest.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="message" /> is <c>null</c>.</exception>
    public static byte[] Digest(byte[] message)
    {
        // An engine running this needs its own array for the key.
        return Digest(message, new byte[0]);
    }

    /// <summary>Computes the digest of a message under a key.</summary>
    /// <param name="message">The bytes to digest.</param>
    /// <param name="key">A key of at most thirty two bytes. An empty key gives the unkeyed digest.</param>
    /// <returns>The thirty two byte digest.</returns>
    /// <exception cref="ArgumentNullException">Occurs when either argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Occurs when the key is longer than a digest.</exception>
    public static byte[] Digest(byte[] message, byte[] key)
    {
#if VMGUARDS
        if (message is null) throw new ArgumentNullException(nameof(message));
        if (key is null) throw new ArgumentNullException(nameof(key));
        if (key.Length > DigestBytes)
            throw new ArgumentException("A key longer than the digest is not taken.", nameof(key));
#endif

        var digest = new byte[DigestBytes];
        Digest(message, key, digest, new uint[WorkWords]);

        return digest;
    }

    /// <summary>Computes the digest of a message under a key in memory of the caller.</summary>
    /// <param name="message">The bytes to digest.</param>
    /// <param name="key">A key of at most thirty two bytes. An empty key gives the unkeyed digest.</param>
    /// <param name="digest">Receives the thirty two bytes. It may be the key.</param>
    /// <param name="work">
    ///     At least <see cref="WorkWords" /> words. They give the digest away until they are cleared.
    /// </param>
    public static void Digest(byte[] message, byte[] key, byte[] digest, uint[] work)
    {
        for (var i = 0; i < StateWords; i++) work[i] = Iv[i];
        work[0] ^= 0x01010000u ^ ((uint)key.Length << 8) ^ DigestBytes;

        ulong counted = 0;
        var at = 0;

        // The key block is also the last block when the message is empty.
        if (key.Length > 0)
        {
            counted = BlockBytes;
            Compress(work, key, 0, key.Length, counted, message.Length == 0);
        }

        if (key.Length == 0 || message.Length > 0)
        {
            for (; message.Length - at > BlockBytes; at += BlockBytes)
            {
                counted += BlockBytes;
                Compress(work, message, at, BlockBytes, counted, false);
            }

            counted += (ulong)(message.Length - at);
            Compress(work, message, at, message.Length - at, counted, true);
        }

        for (var i = 0; i < DigestBytes; i++) digest[i] = (byte)(work[i >> 2] >> ((i & 3) * 8));
    }

    private static void Compress(uint[] work, byte[] bytes, int from, int count, ulong counted, bool last)
    {
        for (var i = 0; i < BlockWords; i++) work[MessageAt + i] = 0;
        for (var i = 0; i < count; i++) work[MessageAt + (i >> 2)] |= (uint)bytes[from + i] << ((i & 3) * 8);

        for (var i = 0; i < StateWords; i++)
        {
            work[WorkingAt + i] = work[i];
            work[WorkingAt + StateWords + i] = Iv[i];
        }

        work[WorkingAt + 12] ^= (uint)counted;
        work[WorkingAt + 13] ^= (uint)(counted >> 32);
        if (last) work[WorkingAt + 14] ^= 0xFFFFFFFFu;

        for (var round = 0; round < Rounds; round++)
        {
            var s = Sigma[round];
            for (var mix = 0; mix < 8; mix++)
            {
                var lane = mix * 4;
                Mix(
                    work,
                    WorkingAt + Lanes[lane],
                    WorkingAt + Lanes[lane + 1],
                    WorkingAt + Lanes[lane + 2],
                    WorkingAt + Lanes[lane + 3],
                    work[MessageAt + s[mix * 2]],
                    work[MessageAt + s[(mix * 2) + 1]]);
            }
        }

        for (var i = 0; i < StateWords; i++) work[i] ^= work[WorkingAt + i] ^ work[WorkingAt + StateWords + i];
    }

    private static void Mix(uint[] v, int a, int b, int c, int d, uint x, uint y)
    {
        unchecked
        {
            v[a] = v[a] + v[b] + x;
            v[d] = RotateRight(v[d] ^ v[a], 16);
            v[c] = v[c] + v[d];
            v[b] = RotateRight(v[b] ^ v[c], 12);
            v[a] = v[a] + v[b] + y;
            v[d] = RotateRight(v[d] ^ v[a], 8);
            v[c] = v[c] + v[d];
            v[b] = RotateRight(v[b] ^ v[c], 7);
        }
    }

    private static uint RotateRight(uint value, int bits)
    {
        return (value >> bits) | (value << (32 - bits));
    }
}
