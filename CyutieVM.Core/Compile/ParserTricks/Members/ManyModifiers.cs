namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Puts more modifiers on one local than a reader can recurse through.</summary>
internal sealed class ManyModifiers : LocalModifierTrick
{
    private const int Count = 300000;

    public override string Name => "many-modifiers";

    protected override byte[] CreateModifiers(ImageEditor image)
    {
        var modifiers = new byte[2 * Count];
        for (var at = 0; at < modifiers.Length; at += 2)
        {
            modifiers[at] = 0x20;
            modifiers[at + 1] = 0x05;
        }

        return modifiers;
    }
}
