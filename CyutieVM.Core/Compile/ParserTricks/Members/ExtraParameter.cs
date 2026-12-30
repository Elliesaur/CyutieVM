using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Adds a method with a parameter row numbered past the end of its signature.</summary>
internal sealed class ExtraParameter : ImageTrick
{
    /// <summary>The signature of an instance method with no parameters and no result.</summary>
    private static readonly byte[] Signature = [0x20, 0x00, 0x01];

    public override string Name => "extra-parameter";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Apply(ImageEditor image)
    {
        image.AddType(TypeAttributes.Interface, extends: 0);
        image.AddAbstractMethod(image.AddName(), image.AddBlob(Signature));
        image.Add(new ParameterDefinitionRow(0, ushort.MaxValue, image.AddName()));
    }
}
