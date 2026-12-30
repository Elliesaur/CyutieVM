using CyutieVM.Core.Vm.Dispatch;

namespace CyutieVM.Core.Vm.Blocks;

/// <summary>Provides rolling instruction block encryption keyed by the path to each block.</summary>
public sealed class RollingBlockEncryption
{
    private const ulong ConstantPoolTweak = 0x436F6E7374506F6FUL;

    private readonly ulong _buildSeed;
    private readonly ulong[]? _currentKeys;
    private readonly byte[][] _encryptedBlocks;
    private readonly bool[]? _renewable;

    private readonly ulong?[] _resetKeys;

    // A block that is rewritten on entry must be entered every time. Skipping it would leave the stored ciphertext a
    // step behind its key. Other blocks decrypt the same way whenever they are entered from the same place and can be
    // cached.
    internal readonly bool[] Renews;

    // A block with its own key decrypts the same from every predecessor. A chaining block's key comes from the route
    // that reached it.
    internal readonly bool[] OwnKey;

    // A binding changes a block's reset key while the program runs. A region materialized under an earlier count is
    // stale.
    internal int BindCount;

    /// <summary>Initializes a new instance of the <see cref="RollingBlockEncryption" /> class.</summary>
    /// <param name="encryptedBlocks">The encrypted instruction blocks indexed by block identifier.</param>
    /// <param name="resetKeys">
    ///     The static key each block resets to. <c>null</c> means that the block chains from its one predecessor.
    /// </param>
    /// <param name="buildSeed">The build seed the keystream is bound to.</param>
    /// <exception cref="ArgumentNullException">Occurs when either array is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Occurs when the two arrays disagree on the block count.</exception>
    public RollingBlockEncryption(byte[][] encryptedBlocks, ulong?[] resetKeys, ulong buildSeed)
        : this(encryptedBlocks, resetKeys, buildSeed, null)
    {
    }

    /// <summary>Initializes an encryption that optionally re-encrypts each block as it is left.</summary>
    /// <param name="encryptedBlocks">The encrypted instruction blocks indexed by block identifier.</param>
    /// <param name="resetKeys">
    ///     The static key each block resets to. <c>null</c> means that the block chains from its one predecessor.
    /// </param>
    /// <param name="buildSeed">The build seed the keystream is bound to.</param>
    /// <param name="renewable">
    ///     For each block whether it is stored under a fresh key once it is read. <c>null</c> means none.
    /// </param>
    /// <exception cref="ArgumentNullException">Occurs when either array is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Occurs when the two arrays disagree on the block count.</exception>
    public RollingBlockEncryption(
        byte[][] encryptedBlocks, ulong?[] resetKeys, ulong buildSeed, bool[]? renewable)
    {
#if VMGUARDS
            if (encryptedBlocks is null) throw new ArgumentNullException(nameof(encryptedBlocks));
            if (resetKeys is null) throw new ArgumentNullException(nameof(resetKeys));
            if (encryptedBlocks.Length != resetKeys.Length)
                throw new ArgumentException(
                    "Every block needs a reset entry.",
                    nameof(resetKeys));
#endif

        _encryptedBlocks = encryptedBlocks;

        _resetKeys = resetKeys;
        _buildSeed = buildSeed;

        Renews = new bool[encryptedBlocks.Length];
        for (var block = 0; block < Renews.Length; block++)
            Renews[block] = renewable is not null && block < renewable.Length && renewable[block];

        OwnKey = new bool[encryptedBlocks.Length];
        for (var block = 0; block < OwnKey.Length; block++)
            OwnKey[block] = resetKeys[block] is not null;

        if (renewable is null || Array.IndexOf(renewable, true) < 0) return;

        _renewable = renewable;

        var current = new ulong[resetKeys.Length];
        for (var i = 0; i < resetKeys.Length; i++)
            current[i] = i < renewable.Length && renewable[i]
                ? resetKeys[i].GetValueOrDefault()
                : 0UL;

        _currentKeys = current;
    }

    /// <summary>Gets or sets the log of every block returned. <c>null</c> records none.</summary>
    internal List<ReadOnlyMemory<byte>>? BlockLog { get; set; }

    /// <summary>Gets whether a block is stored again under a fresh key once it is read.</summary>
    public bool RewritesStoredBlocks => _currentKeys is not null;

    /// <summary>Builds the encryption of a whole program with one resetting block per region.</summary>
    /// <param name="encryptedBlocks">The encrypted blocks in region order.</param>
    /// <param name="buildSeed">The build seed the keystream is bound to.</param>
    /// <returns>The decryptor for that program.</returns>
    /// <exception cref="ArgumentNullException">
    ///     Occurs when <paramref name="encryptedBlocks" /> is <c>null</c>.
    /// </exception>
    public static RollingBlockEncryption OverRegions(IReadOnlyList<byte[]> encryptedBlocks, ulong buildSeed)
    {
        return OverRegions(encryptedBlocks, buildSeed, false);
    }

    /// <summary>Builds the encryption of a whole program that can re-encrypt each block as it is left.</summary>
    /// <param name="encryptedBlocks">The encrypted blocks in region order.</param>
    /// <param name="buildSeed">The build seed the keystream is bound to.</param>
    /// <param name="metamorphic">Whether a block is stored again under a fresh key once it is read.</param>
    /// <returns>The decryptor for that program.</returns>
    /// <exception cref="ArgumentNullException">
    ///     Occurs when <paramref name="encryptedBlocks" /> is <c>null</c>.
    /// </exception>
    public static RollingBlockEncryption OverRegions(
        IReadOnlyList<byte[]> encryptedBlocks, ulong buildSeed, bool metamorphic)
    {
#if VMGUARDS
            if (encryptedBlocks is null) throw new ArgumentNullException(nameof(encryptedBlocks));
#endif

        var keys = new ulong?[encryptedBlocks.Count];
        for (var i = 0; i < keys.Length; i++)
            keys[i] = KeyedDispatch.RegionKey(buildSeed, i);

        var renewable = metamorphic ? new bool[keys.Length] : null;
        if (renewable is not null) Array.Fill(renewable, true);

        return new RollingBlockEncryption([.. encryptedBlocks], keys, buildSeed, renewable);
    }

    /// <summary>Builds the encryption over a program in which some regions chain from the region before them.</summary>
    /// <param name="encryptedBlocks">The encrypted blocks in region order.</param>
    /// <param name="buildSeed">The build seed the keystream is bound to.</param>
    /// <param name="chained">For each region whether it decodes under the key left by the region before it.</param>
    /// <param name="renewable">
    ///     For each region whether it is stored under a fresh key once it is read. <c>null</c> means none.
    /// </param>
    /// <returns>The decryptor for that program.</returns>
    /// <exception cref="ArgumentNullException">Occurs when either array is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Occurs when the two arrays disagree on the region count.</exception>
    public static RollingBlockEncryption OverRegions(
        IReadOnlyList<byte[]> encryptedBlocks, ulong buildSeed, bool[] chained,
        bool[]? renewable = null)
    {
#if VMGUARDS
            if (encryptedBlocks is null) throw new ArgumentNullException(nameof(encryptedBlocks));
            if (chained is null) throw new ArgumentNullException(nameof(chained));
            if (encryptedBlocks.Count != chained.Length)
                throw new ArgumentException(
                    "Every region needs a chaining flag.",
                    nameof(chained));
#endif

        // A chaining region has no key of its own. Marking it renewable too would decode it under zero and return
        // garbage without an error.
#if VMGUARDS
        if (renewable is not null)
            for (var i = 0; i < chained.Length && i < renewable.Length; i++)
                if (chained[i] && renewable[i])
                    throw new ArgumentException(
                        "A chaining region has no key to store itself under again and cannot be renewable.",
                        nameof(renewable));
#endif

        var keys = new ulong?[encryptedBlocks.Count];
        for (var i = 0; i < keys.Length; i++)
            keys[i] = chained[i] ? null : KeyedDispatch.RegionKey(buildSeed, i);

        return new RollingBlockEncryption([.. encryptedBlocks], keys, buildSeed, renewable);
    }

    /// <summary>Replaces the key the build wrote for a region with a key a run derived.</summary>
    /// <param name="blockId">The region whose key is bound.</param>
    /// <param name="key">The derived key it resets to from now on.</param>
    /// <exception cref="ArgumentOutOfRangeException">Occurs when no block has that identifier.</exception>
    public void Bind(int blockId, ulong key)
    {
#if VMGUARDS
            if (blockId < 0 || blockId >= _resetKeys.Length)
                throw new ArgumentOutOfRangeException(nameof(blockId), "No block has that identifier.");
#endif

        _resetKeys[blockId] = key;
        BindCount++;

        if (_currentKeys is { } current && _renewable is { } table
            && blockId < table.Length && table[blockId])
            current[blockId] = key;
    }

    /// <summary>Clears the plaintext of a block the machine has left.</summary>
    /// <param name="block">The bytes <see cref="EnterBlock" /> returned for that block.</param>
    public unsafe void ReleaseBlock(ReadOnlyMemory<byte> block)
    {
        var bytes = block.Span;
        fixed (byte* start = bytes)
        {
            new Span<byte>(start, bytes.Length).Clear();
        }
    }

    /// <summary>Decrypts a block into a buffer the caller owns and grows it if needed.</summary>
    /// <param name="blockId">The identifier of the block to enter.</param>
    /// <param name="rollingKey">The key of the arriving route. It is advanced to this block's key.</param>
    /// <param name="into">The caller's buffer. It is replaced if it is too small for this block.</param>
    /// <returns>The block's plaintext within the caller's buffer.</returns>
    public ReadOnlyMemory<byte> EnterBlock(int blockId, ref ulong rollingKey, ref byte[]? into)
    {
#if VMGUARDS
            if (blockId < 0 || blockId >= _encryptedBlocks.Length)
                throw new ArgumentOutOfRangeException(nameof(blockId), "No block has that identifier.");
#endif

        var stored = _encryptedBlocks[blockId];
        if (into is null || into.Length < stored.Length) into = new byte[stored.Length];

        var renews = _renewable is { } table && blockId < table.Length && table[blockId];

        rollingKey = renews
            ? _currentKeys![blockId]
            : _resetKeys[blockId] ?? KeyedDispatch.Advance(rollingKey, _buildSeed);

        Mask(stored, into, KeyFor(rollingKey, _buildSeed), _buildSeed);

        if (renews)
        {
            // Masking is its own inverse. Masking the plaintext with a fresh key gives the new ciphertext.
            var next = KeyedDispatch.Advance(_currentKeys![blockId] ^ (ulong)blockId, _buildSeed);
            Mask(into.AsSpan(0, stored.Length), stored, KeyFor(next, _buildSeed), _buildSeed);
            _currentKeys[blockId] = next;
        }

        var plain = new ReadOnlyMemory<byte>(into, 0, stored.Length);
        BlockLog?.Add(plain);

        return plain;
    }

    /// <summary>Gets the bytes a block is stored under right now.</summary>
    /// <param name="blockId">The identifier of the block to read.</param>
    /// <returns>That block's stored ciphertext.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Occurs when no block has that identifier.</exception>
    public ReadOnlyMemory<byte> ReadStoredBlock(int blockId)
    {
#if VMGUARDS
            if (blockId < 0 || blockId >= _encryptedBlocks.Length)
                throw new ArgumentOutOfRangeException(nameof(blockId), "No block has that identifier.");
#endif

        return _encryptedBlocks[blockId];
    }

    /// <summary>Encrypts a block under the running key at build time.</summary>
    /// <param name="block">The plain instructions of the block.</param>
    /// <param name="runningKey">The running key the block is encrypted under.</param>
    /// <param name="buildSeed">The build seed the keystream is bound to.</param>
    /// <returns>The encrypted block bytes.</returns>
    public static byte[] EncryptBlock(ReadOnlySpan<Instruction> block, ulong runningKey, ulong buildSeed)
    {
        var serialized = Blob.SerializeBlock(block);
        var sealed_ = new byte[serialized.Length];
        Mask(serialized, sealed_, KeyFor(runningKey, buildSeed), buildSeed);

        return sealed_;
    }

    /// <summary>Masks one entry of the constant pool under a key of its own.</summary>
    /// <param name="text">The entry's bytes.</param>
    /// <param name="buildSeed">The seed the mask's key derives from.</param>
    /// <param name="index">The entry's position. It separates the entry's key from the keys of other entries.</param>
    /// <returns>The masked entry. Masking it again removes the mask.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="text" /> is <c>null</c>.</exception>
    public static byte[] MaskConstant(byte[] text, ulong buildSeed, int index)
    {
#if VMGUARDS
        if (text is null) throw new ArgumentNullException(nameof(text));
#endif

        var masked = new byte[text.Length];
        Mask(
            text,
            masked,
            KeyedDispatch.Advance(buildSeed ^ ConstantPoolTweak ^ unchecked((ulong)index), buildSeed),
            buildSeed);

        return masked;
    }

    /// <summary>Masks the constant pool of a blob or removes its mask.</summary>
    /// <param name="pool">The pool's bytes.</param>
    /// <param name="buildSeed">The seed every key in this build derives from.</param>
    /// <returns>A new buffer with the mask applied.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="pool" /> is <c>null</c>.</exception>
    public static byte[] MaskConstantPool(byte[] pool, ulong buildSeed)
    {
#if VMGUARDS
            if (pool is null) throw new ArgumentNullException(nameof(pool));
#endif

        var masked = new byte[pool.Length];
        Mask(pool, masked, KeyedDispatch.Advance(buildSeed ^ ConstantPoolTweak, buildSeed), buildSeed);

        return masked;
    }

    private static ulong KeyFor(ulong rollingKey, ulong buildSeed)
    {
        return KeyedDispatch.Advance(rollingKey ^ buildSeed, buildSeed);
    }

    /// <summary>
    ///     XORs the payload with the keystream of a key into a buffer that may be the payload's own storage.
    /// </summary>
    private static void Mask(ReadOnlySpan<byte> payload, Span<byte> into, ulong key, ulong seed)
    {
        var state = key;
        for (var i = 0; i < payload.Length; i++)
        {
            if (i % 8 == 0) state = KeyedDispatch.Advance(state, seed);
            into[i] = (byte)(payload[i] ^ (byte)(state >> (i % 8 * 8)));
        }
    }
}
