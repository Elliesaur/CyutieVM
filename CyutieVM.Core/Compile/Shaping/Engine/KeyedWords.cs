using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>The two key values one body's forms are written over.</summary>
internal sealed class KeyedWords
{
    public KeyedWords(KeyWord first, KeyWord second)
    {
        First = first;
        Second = second;
    }

    public KeyWord First { get; }

    public KeyWord Second { get; }
}
