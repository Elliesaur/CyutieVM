using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Adds methods whose parameter lists alternate. Every second one has them all.</summary>
internal sealed class AlternatingParameters : ImageTrick
{
    private const int Methods = 20000;
    private const int Parameters = 60000;

    /// <summary>The signature of an instance method with no parameters and no result.</summary>
    private static readonly byte[] Signature = [0x20, 0x00, 0x01];

    public override string Name => "alternating-parameters";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Apply(ImageEditor image)
    {
        image.AddType(TypeAttributes.Interface, extends: 0);
        var first = (uint)image.Rows<ParameterDefinitionRow>().Count + 1;
        var name = image.AddName();
        var signature = image.AddBlob(Signature);
        for (var at = 0; at < Methods; at++)
            image.AddAbstractMethod(name, signature, at % 2 == 0 ? first : first + Parameters);

        for (var at = 0; at < Parameters; at++) image.Add(new ParameterDefinitionRow(0, (ushort)(at + 1), name));
    }
}
