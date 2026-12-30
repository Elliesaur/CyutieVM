using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>States a length for each local signature that ends before its first type.</summary>
internal sealed class ShortLocals : ImageTrick
{
    private const byte LocalSignature = 0x07;

    public override string Name => "short-locals";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Apply(ImageEditor image)
    {
        var rows = image.Rows<StandAloneSignatureRow>();
        for (var row = 1u; row <= rows.Count; row++)
        {
            ref var signature = ref rows.GetRowRef(row);
            var content = image.ReadBlob(signature.Signature);
            if (content is not [LocalSignature, ..] || image.DescribedLocals.Contains(row)) continue;

            signature.Signature = image.AddShortBlob(content, content[1] < 0x80 ? 2 : 3);
            image.Offer(new MetadataToken(TableIndex.StandAloneSig, row));
        }
    }
}
