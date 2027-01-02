using CyutieVM.Core.Vm.Blocks;
using CyutieVM.Core.Vm.Crypto;

namespace CyutieVM.Core.Vm.Syscalls;

/// <summary>Derives a key from a run of cells in the program and assigns it to a region.</summary>
public static class SecretService
{
    /// <summary>How many rounds a derivation uses when a build does not specify.</summary>
    public const int Rounds = 4096;

    private static RollingBlockEncryption? _decryptor;

    private static byte[]? _salt;

    /// <summary>The regions a run binds in key expansion order.</summary>
    private static int[]? _regions;

    private static int _rounds;

    /// <summary>Registers the host call that derives and binds.</summary>
    /// <param name="port">The boundary to register into.</param>
    /// <param name="decryptor">The regions this build encrypted. A run may bind one of them.</param>
    /// <param name="seed">The build seed that the salt is read from.</param>
    /// <param name="regions">The regions a run binds in key expansion order.</param>
    /// <param name="rounds">How many rounds the derivation runs as stored in the container.</param>
    /// <exception cref="ArgumentNullException">Occurs when any reference argument is <c>null</c>.</exception>
    public static void RegisterInto(
        Port port, RollingBlockEncryption decryptor, ulong seed, int[] regions, int rounds)
    {
#if VMGUARDS
        if (port is null) throw new ArgumentNullException(nameof(port));
        if (decryptor is null) throw new ArgumentNullException(nameof(decryptor));
        if (regions is null) throw new ArgumentNullException(nameof(regions));
#endif

        _decryptor = decryptor;
        _salt = SaltOf(seed);
        _regions = regions;
        _rounds = rounds;

        port.RegisterRun(port.Numbering.BindSecret, new RunCall(BindCells));
        port.Register(port.Numbering.BindSecretText, new Call(BindText));
    }

    /// <summary>Reads a host string as cells with one character each.</summary>
    /// <param name="text">The string the handle refers to. It is <c>null</c> for a null reference.</param>
    /// <returns>The characters as cells. Empty for a null reference.</returns>
    public static long[] Characters(object? text)
    {
        if (text is not string held) return [];

        var cells = new long[held.Length];
        for (var i = 0; i < cells.Length; i++) cells[i] = held[i];

        return cells;
    }

    /// <summary>Derives a key from a run of characters and gives every region its own key.</summary>
    /// <param name="decryptor">The regions this build encrypted.</param>
    /// <param name="cells">The candidate characters with one per cell.</param>
    /// <param name="salt">The salt of the derivation.</param>
    /// <param name="regions">The regions to bind in key expansion order.</param>
    /// <param name="rounds">How many rounds the derivation runs.</param>
    /// <returns>Always zero.</returns>
    public static long BindAll(
        RollingBlockEncryption decryptor, long[] cells, byte[] salt, int[] regions, int rounds)
    {
        var derived = SecretDerivation.Derive(Message(cells), salt, rounds);
        for (var ordinal = 0; ordinal < regions.Length; ordinal++)
            decryptor.Bind(regions[ordinal], KeyOf(derived, ordinal));

        Array.Clear(derived);

        return 0;
    }

    /// <summary>Gets the salt of a build. It is the build seed.</summary>
    /// <param name="seed">The build seed.</param>
    /// <returns>The eight bytes of the seed in little-endian order.</returns>
    public static byte[] SaltOf(ulong seed)
    {
        var salt = new byte[8];
        for (var i = 0; i < 8; i++) salt[i] = (byte)(seed >> (i * 8));

        return salt;
    }

    /// <summary>Encodes a run of characters as the bytes a key is derived from.</summary>
    /// <param name="cells">The characters with one per cell.</param>
    /// <returns>Two bytes per character in little-endian order.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="cells" /> is <c>null</c>.</exception>
    public static byte[] Message(long[] cells)
    {
#if VMGUARDS
        if (cells is null) throw new ArgumentNullException(nameof(cells));
#endif

        var message = new byte[cells.Length * 2];
        for (var i = 0; i < cells.Length; i++)
        {
            message[i * 2] = (byte)cells[i];
            message[(i * 2) + 1] = (byte)(cells[i] >> 8);
        }

        return message;
    }

    /// <summary>Gets the key that decodes one region of a bound run.</summary>
    /// <param name="derived">The key derived from the secret.</param>
    /// <param name="ordinal">The position of the region in the run counted from the first.</param>
    /// <returns>That region's key.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="derived" /> is <c>null</c>.</exception>
    public static ulong KeyOf(byte[] derived, int ordinal)
    {
#if VMGUARDS
        if (derived is null) throw new ArgumentNullException(nameof(derived));
#endif

        // The label is written byte by byte to keep a constant table out of artifacts that may not need it.
        var info = new byte[10];
        info[0] = 0x72;
        info[1] = 0x65;
        info[2] = 0x67;
        info[3] = 0x69;
        info[4] = 0x6F;
        info[5] = 0x6E;
        info[6] = (byte)ordinal;
        info[7] = (byte)(ordinal >> 8);
        info[8] = (byte)(ordinal >> 16);
        info[9] = (byte)(ordinal >> 24);

        var expanded = SecretDerivation.Expand(derived, info, 8);

        ulong key = 0;
        for (var i = 0; i < 8; i++) key |= (ulong)expanded[i] << (i * 8);

        return key;
    }

    private static long BindCells(Port boundary, long[] arguments, long[] cells)
    {
        return BindAll(_decryptor!, cells, _salt!, _regions!, _rounds);
    }

    private static long BindText(Port boundary, long[] arguments)
    {
        return BindAll(
            _decryptor!,
            Characters(Port.In(boundary, arguments[boundary.Numbering.RunAddress], typeof(string))),
            _salt!,
            _regions!,
            _rounds);
    }
}
