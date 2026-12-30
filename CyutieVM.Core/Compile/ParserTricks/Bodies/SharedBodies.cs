using AsmResolver;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Compile.ParserTricks.Bodies;

/// <summary>Adds methods that share one large body. A reader decodes it once for each of them.</summary>
internal sealed class SharedBodies : ImageTrick
{
    private const int Count = 20000;
    private const int Size = 0x40000;

    public override string Name => "shared-bodies";

    public override ParserTrickLayer Layer => ParserTrickLayer.Bodies;

    public override void Apply(ImageEditor image)
    {
        image.AddType();
        var code = new CodeWriter();
        while (code.Position < Size) code.Write(CilCode.Nop);

        var body = code.Write(CilCode.Ldarg_0, CilCode.Ret).CreateBody();
        image.AddStaticMethod(body.ToReference());
        for (var at = 1; at < Count; at++) image.AddStaticMethod(new PlacedBody(body));
    }
}
