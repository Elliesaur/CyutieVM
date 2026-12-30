using System.Security.Cryptography;

namespace CyutieVM.Core.Crypto.Primitives;

/// <summary>Derives keys with HKDF over SHA-256 as specified by RFC 5869.</summary>
internal sealed class HkdfSha256 : IKdf
{
    public byte[] Derive(ReadOnlySpan<byte> secret, ReadOnlySpan<byte> salt, ReadOnlySpan<byte> info, int length)
    {
        if (length <= 0)
            throw new ArgumentOutOfRangeException(nameof(length), length, "A derived key has a length.");
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, secret.ToArray(), length, salt.ToArray(), info.ToArray());
    }
}
