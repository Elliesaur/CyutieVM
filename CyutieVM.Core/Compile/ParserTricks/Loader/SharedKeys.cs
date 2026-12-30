using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Loader;

/// <summary>Adds assembly references that share one large public key token.</summary>
internal sealed class SharedKeys : ImageTrick
{
    private const int Count = 20000;
    private const int Size = 0x100000;

    public override string Name => "shared-keys";

    public override ParserTrickLayer Layer => ParserTrickLayer.Loader;

    public override void Apply(ImageEditor image)
    {
        var name = image.AddName();
        var key = image.AddBlob(new byte[Size]);
        for (var at = 0; at < Count; at++)
            image.Add(new AssemblyReferenceRow(4, 0, 0, 0, 0, key, name, 0, 0));
    }
}
