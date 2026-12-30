
namespace CyutieVM.Core;

/// <summary>Derives keying material from a secret, a salt and a context label.</summary>
public interface IKdf
{
    /// <summary>Derives keying material from a secret, a salt and context info.</summary>
    /// <param name="secret">The input keying material.</param>
    /// <param name="salt">The salt binding the derivation.</param>
    /// <param name="info">The context info separating one purpose from another.</param>
    /// <param name="length">The number of bytes to derive.</param>
    /// <returns>The derived keying material.</returns>
    byte[] Derive(ReadOnlySpan<byte> secret, ReadOnlySpan<byte> salt, ReadOnlySpan<byte> info, int length);
}
