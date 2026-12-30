using System.Text;

namespace CyutieVM.Core.Crypto.Keys;

/// <summary>Binds execution to the watermark.</summary>
internal sealed class KeyBinding
{
    public const int BuildKeyLength = 32;

    private readonly IKdf _kdf;

    public KeyBinding(IKdf kdf)
    {
        _kdf = kdf;
    }

    private static ReadOnlySpan<byte> BuildKeyInfo => "cyutievm/build-key/v1"u8;

    public byte[] DeriveBuildKey(ReadOnlySpan<byte> buildSecret, Mark mark)
    {
        return _kdf.Derive(buildSecret, mark.ToSalt(), BuildKeyInfo, BuildKeyLength);
    }

    public byte[] DeriveSubkey(ReadOnlySpan<byte> buildKey, string purpose, int length)
    {
        if (string.IsNullOrEmpty(purpose))
            throw new ArgumentException("A subkey's purpose cannot be empty.", nameof(purpose));
        if (length <= 0)
            throw new ArgumentOutOfRangeException(nameof(length), length, "A subkey has a positive length.");

        return _kdf.Derive(buildKey, [], Encoding.UTF8.GetBytes(purpose), length);
    }
}
