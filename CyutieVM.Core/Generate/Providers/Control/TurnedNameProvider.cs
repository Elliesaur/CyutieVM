using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Generate.Providers.Control;

/// <summary>Names an operation by a word that is turned and keyed by the position control is at.</summary>
internal abstract partial class TurnedNameProvider : StoreJumpProvider
{
    private const string RotationPurpose = "turn";

    private const string KeyStride = "key-stride";

    private const string KeyOrigin = "key-origin";

    private const string EntryKey = "entry-key";

    private const int LeastRotation = 5;

    private const ulong RotationSpan = 53;

    protected override string Wrapped => "as-a-word-turned-and-keyed-by-the-position";

    protected override long Opened(long destination, ControlKeys keys)
    {
        return unchecked((long)RotateLeft((ulong)destination ^ Entry(keys) ^ keys.Key(), Rotation(keys)));
    }

    protected override long Named(long from, long destination, ControlKeys keys)
    {
        return unchecked((long)RotateLeft((ulong)destination ^ Key(from, keys) ^ keys.Key(), Rotation(keys)));
    }

    private static int Rotation(ControlKeys keys)
    {
        return LeastRotation + (int)(keys.Word(RotationPurpose) % RotationSpan);
    }

    private static ulong Stride(ControlKeys keys)
    {
        return keys.Cut(KeyStride) | 1UL;
    }

    private static ulong Origin(ControlKeys keys)
    {
        return keys.Cut(KeyOrigin);
    }

    private static ulong Entry(ControlKeys keys)
    {
        return keys.Cut(EntryKey);
    }

    private static ulong RotateLeft(ulong word, int turn)
    {
        return (word << turn) | (word >> (Redirections.ConditionBits - turn));
    }

    private static ulong Key(long from, ControlKeys keys)
    {
        return unchecked((ulong)from * Stride(keys) + Origin(keys));
    }
}
