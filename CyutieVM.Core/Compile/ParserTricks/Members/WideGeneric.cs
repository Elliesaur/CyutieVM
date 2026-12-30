using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

internal sealed class WideGeneric : ImageTrick
{
    private const int Count = 20000;

    private static readonly byte[] Signature = [0x20, 0x00, 0x01];

    public override string Name => "wide-generic";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Apply(ImageEditor image)
    {
        var owner = image.Encode(CodedIndex.TypeOrMethodDef, TableIndex.TypeDef, image.AddType());
        image.InsertGenericParameters(owner, Count);
        var name = image.AddName();
        var signature = image.AddBlob(Signature);
        for (var at = 0; at < Count; at++) image.AddAbstractMethod(name, signature);
    }
}
