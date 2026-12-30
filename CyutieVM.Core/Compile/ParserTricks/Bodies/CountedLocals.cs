using AsmResolver;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Bodies;

/// <summary>
///     Adds methods whose locals signature counts far more locals than it lists. A reader that reads past the end
///     creates all of them for each method.
/// </summary>
internal sealed class CountedLocals : ImageTrick
{
    private const int Methods = 1000;

    private const int Counted = ushort.MaxValue;

    private const byte LocalSignatureKind = 0x07;

    public override string Name => "counted-locals";

    public override ParserTrickLayer Layer => ParserTrickLayer.Bodies;

    public override void Apply(ImageEditor image)
    {
        image.AddType();
        var signature = image.AddBlob([LocalSignatureKind, .. ImageEditor.Compress(Counted)]);

        // A reader finds this behind the signature. It has to exist and consist of types.
        image.AddBlob([.. Enumerable.Repeat((byte)ElementType.I8, Counted)]);

        var code = new CodeWriter
        {
            Locals = new MetadataToken(TableIndex.StandAloneSig, image.Add(new StandAloneSignatureRow(signature)))
        };
        var body = code.Write(CilCode.Ldarg_0, CilCode.Ret).CreateBody();
        image.AddStaticMethod(body.ToReference());
        for (var at = 1; at < Methods; at++) image.AddStaticMethod(new PlacedBody(body));
    }
}
