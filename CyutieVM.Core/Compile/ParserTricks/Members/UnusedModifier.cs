namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Puts a modifier on a local. Its type has a signature that a reader fails to parse.</summary>
internal sealed class UnusedModifier : LocalModifierTrick
{
    private readonly byte[] _signature;

    public UnusedModifier(string name, byte[] signature)
    {
        Name = name;
        _signature = signature;
    }

    public override string Name { get; }

    protected override byte[] CreateModifiers(ImageEditor image)
    {
        return [0x20, .. image.AddTypeSpecification(_signature)];
    }
}
