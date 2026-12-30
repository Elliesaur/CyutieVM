using System.Buffers.Binary;

namespace CyutieVM.Core;

/// <summary>Identifies one build and its licensee.</summary>
public sealed class Mark
{
    /// <summary>Gets the stable identifier of the licensee this build was issued to.</summary>
    public required ReadOnlyMemory<byte> LicenseeId { get; init; }

    /// <summary>Gets the random nonce that makes every build a different one.</summary>
    public required ReadOnlyMemory<byte> BuildNonce { get; init; }

    /// <summary>Encodes this mark canonically.</summary>
    /// <returns>The canonical length-prefixed encoding of the mark.</returns>
    public byte[] ToSalt()
    {
        var licensee = LicenseeId.Span;
        var nonce = BuildNonce.Span;

        var salt = new byte[8 + licensee.Length + nonce.Length];
        var cursor = salt.AsSpan();

        BinaryPrimitives.WriteInt32BigEndian(cursor, licensee.Length);
        licensee.CopyTo(cursor[4..]);
        cursor = cursor[(4 + licensee.Length)..];

        BinaryPrimitives.WriteInt32BigEndian(cursor, nonce.Length);
        nonce.CopyTo(cursor[4..]);

        return salt;
    }

    /// <summary>Reads a mark back from the encoding <see cref="ToSalt" /> writes.</summary>
    /// <param name="salt">The buffer to read from. It may contain further fields after the mark.</param>
    /// <param name="consumed">How many bytes the mark occupied.</param>
    /// <returns>The decoded mark.</returns>
    /// <exception cref="ArgumentException">Occurs when the encoding is truncated or malformed.</exception>
    public static Mark FromSalt(ReadOnlySpan<byte> salt, out int consumed)
    {
        var licensee = ReadField(salt, 0, nameof(salt));
        var nonce = ReadField(salt, 4 + licensee.Length, nameof(salt));

        consumed = 8 + licensee.Length + nonce.Length;
        return new Mark { LicenseeId = licensee, BuildNonce = nonce };
    }

    private static byte[] ReadField(ReadOnlySpan<byte> salt, int offset, string parameterName)
    {
        if (salt.Length < offset + 4)
            throw new ArgumentException("A mark's encoding ends inside a length prefix.", parameterName);

        var length = BinaryPrimitives.ReadInt32BigEndian(salt[offset..]);
        if (length < 0 || salt.Length < offset + 4 + length)
            throw new ArgumentException("A mark's field runs past the end of its encoding.", parameterName);

        return salt.Slice(offset + 4, length).ToArray();
    }
}
