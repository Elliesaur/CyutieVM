namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Puts a modifier with no type on the locals of every method.</summary>
internal sealed class MissingModifier : LocalModifierTrick
{
    public override string Name => "missing-modifier";

    protected override bool EveryMethod => true;

    protected override byte[] CreateModifiers(ImageEditor image)
    {
        return [0x20, 0x00];
    }
}
