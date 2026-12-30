using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

internal sealed class ReferencedOverride : ImageTrick
{
    private static readonly byte[] Signature = [0x20, 0x00, 0x01];

    public override string Name => "referenced-override";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override bool KeepsReflection => false;

    public override void Apply(ImageEditor image)
    {
        var owner = image.AddType();
        var method = image.Encode(CodedIndex.MethodDefOrRef, TableIndex.MemberRef, image.Add(new MemberReferenceRow(
            image.Encode(CodedIndex.MemberRefParent, TableIndex.TypeDef, owner),
            image.AddName(),
            image.AddBlob(Signature))));

        image.Insert(new MethodImplementationRow(owner, method, method), row => row.Class);
    }
}
