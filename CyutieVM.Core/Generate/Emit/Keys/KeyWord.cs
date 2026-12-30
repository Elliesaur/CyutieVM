namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>A value the engine derives from its recovered seed and the value the compile expects it to have.</summary>
internal sealed class KeyWord
{
    public KeyWord(int ordinal, ulong value)
    {
        Ordinal = ordinal;
        Value = value;
    }

    /// <summary>Gets the position of the value in the key word domain.</summary>
    public int Ordinal { get; }

    /// <summary>Gets the value the engine has once it has recovered the seed this compile expects.</summary>
    public ulong Value { get; }
}
