namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Puts a modifier on a local whose types each name the next one twice.</summary>
internal sealed class DoublingTypes : LocalModifierTrick
{
    private const int Levels = 31;

    public override string Name => "doubling-types";

    protected override byte[] CreateModifiers(ImageEditor image)
    {
        var next = image.AddTypeSpecification([0x08]);
        for (var at = 0; at < Levels; at++) next = image.AddTypeSpecification([0x20, .. next, 0x20, .. next, 0x08]);

        return [0x20, .. next];
    }
}
