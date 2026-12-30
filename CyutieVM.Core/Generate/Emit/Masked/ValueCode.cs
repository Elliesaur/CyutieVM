namespace CyutieVM.Core.Generate.Emit.Masked;

/// <summary>
///     How the two words of a value combine. Their exclusive or is the value XORed with a constant. With
///     <see cref="Offsets" /> set it is the value plus a constant.
/// </summary>
internal readonly record struct ValueCode(ulong Constant, bool Offsets = false)
{
    /// <summary>Gets the code of a value whose two words join to the value itself.</summary>
    public static ValueCode None => default;
}
