using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Adds a property with no accessors and a signature that is not one of a property.</summary>
internal sealed class UnusedProperty : ImageTrick
{
    private readonly byte[] _signature;

    public UnusedProperty(string name, byte[] signature)
    {
        Name = name;
        _signature = signature;
    }

    public override string Name { get; }

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Apply(ImageEditor image)
    {
        var owner = image.AddType();
        image.Insert(
            new PropertyMapRow(owner, (uint)image.Rows<PropertyDefinitionRow>().Count + 1), row => row.Parent);
        image.Add(new PropertyDefinitionRow(0, image.AddName(), image.AddBlob(_signature)));
    }
}
