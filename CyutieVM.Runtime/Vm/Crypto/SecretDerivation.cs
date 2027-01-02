namespace CyutieVM.Core.Vm.Crypto;

/// <summary>Derives a key from a secret at a cost chosen by the build and expands it to any length.</summary>
public static class SecretDerivation
{
    /// <summary>The longest salt accepted.</summary>
    public const int MaxSaltBytes = Blake2s.DigestBytes;

    /// <summary>Derives a key from a secret and applies the work factor once.</summary>
    /// <param name="secret">The secret the key is derived from.</param>
    /// <param name="salt">The build's own salt of at most <see cref="MaxSaltBytes" /> bytes.</param>
    /// <param name="rounds">The number of iterations. It must be at least one.</param>
    /// <returns>The derived key with the length of one digest. The caller clears it.</returns>
    /// <exception cref="ArgumentNullException">Occurs when either array is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Occurs when the salt is longer than a key may be.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Occurs when the rounds are fewer than one.</exception>
    public static byte[] Derive(byte[] secret, byte[] salt, int rounds)
    {
#if VMGUARDS
        if (secret is null) throw new ArgumentNullException(nameof(secret));
        if (salt is null) throw new ArgumentNullException(nameof(salt));
        if (salt.Length > MaxSaltBytes)
            throw new ArgumentException("A salt longer than a key may be is not taken.", nameof(salt));
        if (rounds < 1)
            throw new ArgumentOutOfRangeException(nameof(rounds), rounds,
                "A derivation runs at least one round.");
#endif

        // What leads to the key is cleared. A collection may copy an array unless it is pinned.
        var key = GC.AllocateArray<byte>(Blake2s.DigestBytes, pinned: true);
        var message = GC.AllocateArray<byte>(Blake2s.DigestBytes + 4, pinned: true);
        var work = GC.AllocateArray<uint>(Blake2s.WorkWords, pinned: true);
        Blake2s.Digest(secret, salt, key, work);
        for (var round = 0; round < rounds; round++)
        {
            for (var i = 0; i < Blake2s.DigestBytes; i++) message[i] = key[i];
            message[Blake2s.DigestBytes + 0] = (byte)round;
            message[Blake2s.DigestBytes + 1] = (byte)(round >> 8);
            message[Blake2s.DigestBytes + 2] = (byte)(round >> 16);
            message[Blake2s.DigestBytes + 3] = (byte)(round >> 24);
            Blake2s.Digest(message, key, key, work);
        }

        Array.Clear(message);
        Array.Clear(work);

        return key;
    }

    /// <summary>Expands a derived key into as many bytes as the caller needs.</summary>
    /// <param name="key">The derived key.</param>
    /// <param name="info">The purpose of this expansion. It separates the uses of one key.</param>
    /// <param name="length">The number of bytes to return. It must be at least one.</param>
    /// <returns>The expanded bytes.</returns>
    /// <exception cref="ArgumentNullException">Occurs when either array is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Occurs when the key is longer than a key may be.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Occurs when the length is fewer than one byte.</exception>
    public static byte[] Expand(byte[] key, byte[] info, int length)
    {
#if VMGUARDS
        if (key is null) throw new ArgumentNullException(nameof(key));
        if (info is null) throw new ArgumentNullException(nameof(info));
        if (key.Length > MaxSaltBytes)
            throw new ArgumentException("A key longer than a key may be is not taken.", nameof(key));
        if (length < 1)
            throw new ArgumentOutOfRangeException(nameof(length), length,
                "An expansion returns at least one byte.");
#endif

        var expanded = new byte[length];
        var message = new byte[info.Length + 4];
        for (var i = 0; i < info.Length; i++) message[i] = info[i];

        var piece = new byte[Blake2s.DigestBytes];
        var work = new uint[Blake2s.WorkWords];
        var at = 0;
        for (var block = 0; at < length; block++)
        {
            message[info.Length + 0] = (byte)block;
            message[info.Length + 1] = (byte)(block >> 8);
            message[info.Length + 2] = (byte)(block >> 16);
            message[info.Length + 3] = (byte)(block >> 24);

            Blake2s.Digest(message, key, piece, work);
            for (var i = 0; i < piece.Length && at < length; i++) expanded[at++] = piece[i];
        }

        Array.Clear(piece);
        Array.Clear(work);

        return expanded;
    }
}
