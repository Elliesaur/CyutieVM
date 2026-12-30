using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Loader;

/// <summary>Adds assembly references that share one large hash. A reader copies it once for each of them.</summary>
internal sealed class SharedReferences : ImageTrick
{
    private const int Count = 20000;
    private const int Size = 0x100000;

    public override string Name => "shared-references";

    public override ParserTrickLayer Layer => ParserTrickLayer.Loader;

    public override void Apply(ImageEditor image)
    {
        var name = image.AddName();
        var hash = image.AddBlob(new byte[Size]);
        for (var at = 0; at < Count; at++)
            image.Add(new AssemblyReferenceRow(4, 0, 0, 0, 0, 0, name, 0, hash));
    }
}
