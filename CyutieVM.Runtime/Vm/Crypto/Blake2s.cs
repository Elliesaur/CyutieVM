namespace CyutieVM.Core.Vm.Crypto;

/// <summary>Computes the RFC 7693 BLAKE2s-256 digest of a message.</summary>
public static class Blake2s
{
    /// <summary>How many bytes the digest is.</summary>
    public const int DigestBytes = 32;

    private const int BlockBytes = 64;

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

        var h = new uint[8];
        for (var i = 0; i < 8; i++) h[i] = Iv[i];
        h[0] ^= 0x01010000u ^ ((uint)key.Length << 8) ^ DigestBytes;

        var block = new byte[BlockBytes];
        var words = new uint[16];
        var working = new uint[16];
        ulong counted = 0;
        var at = 0;

        // The key block is also the last block when the message is empty.
        if (key.Length > 0)
        {
            for (var i = 0; i < key.Length; i++) block[i] = key[i];
            counted = BlockBytes;
            if (message.Length == 0)
            {
                Compress(h, block, words, working, counted, true);

                return ToDigest(h);
            }

            Compress(h, block, words, working, counted, false);
            for (var i = 0; i < BlockBytes; i++) block[i] = 0;
        }

        while (message.Length - at > BlockBytes)
        {
            for (var i = 0; i < BlockBytes; i++) block[i] = message[at + i];
            counted += BlockBytes;
            Compress(h, block, words, working, counted, false);
            at += BlockBytes;
        }

        for (var i = 0; i < BlockBytes; i++) block[i] = 0;
        var remaining = message.Length - at;
        for (var i = 0; i < remaining; i++) block[i] = message[at + i];
        counted += (ulong)remaining;
        Compress(h, block, words, working, counted, true);

        return ToDigest(h);
    }

    private static byte[] ToDigest(uint[] h)
    {
        var digest = new byte[DigestBytes];
        for (var i = 0; i < 8; i++)
        {
            digest[(i * 4) + 0] = (byte)h[i];
            digest[(i * 4) + 1] = (byte)(h[i] >> 8);
            digest[(i * 4) + 2] = (byte)(h[i] >> 16);
            digest[(i * 4) + 3] = (byte)(h[i] >> 24);
        }

        return digest;
    }

    private static void Compress(uint[] h, byte[] block, uint[] words, uint[] v, ulong counted, bool last)
    {
        for (var i = 0; i < 16; i++)
            words[i] = block[i * 4]
                       | ((uint)block[(i * 4) + 1] << 8)
                       | ((uint)block[(i * 4) + 2] << 16)
                       | ((uint)block[(i * 4) + 3] << 24);

        for (var i = 0; i < 8; i++)
        {
            v[i] = h[i];
            v[i + 8] = Iv[i];
        }

        v[12] ^= (uint)counted;
        v[13] ^= (uint)(counted >> 32);
        if (last) v[14] ^= 0xFFFFFFFFu;

        for (var round = 0; round < Rounds; round++)
        {
            var s = Sigma[round];
            for (var mix = 0; mix < 8; mix++)
            {
                var lane = mix * 4;
                Mix(v, Lanes[lane], Lanes[lane + 1], Lanes[lane + 2], Lanes[lane + 3],
                    words[s[mix * 2]], words[s[(mix * 2) + 1]]);
            }
        }

        for (var i = 0; i < 8; i++) h[i] ^= v[i] ^ v[i + 8];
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
