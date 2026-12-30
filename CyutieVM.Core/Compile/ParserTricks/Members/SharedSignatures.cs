using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

internal sealed class SharedSignatures : ImageTrick
{
    private const int Count = 20000;
    private const int Parameters = 100000;

    public override string Name => "shared-signatures";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Apply(ImageEditor image)
    {
        var signature = new byte[1 + 4 + 1 + Parameters];
        signature[0] = 0x20;
        ImageEditor.Compress(Parameters).CopyTo(signature, 1);
        signature.AsSpan(5).Fill(0x08);
        signature[5] = 0x01;

        image.AddType(TypeAttributes.Interface, extends: 0);
        var name = image.AddName();
        var shared = image.AddBlob(signature);
        for (var at = 0; at < Count; at++) image.AddAbstractMethod(name, shared);
    }
}
