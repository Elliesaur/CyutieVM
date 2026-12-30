using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Loader;

/// <summary>Adds assembly references named by the tails of one long name.</summary>
internal sealed class SharedAssemblyNames : ImageTrick
{
    private const int Count = 20000;
    private const int Length = 1000000;

    public override string Name => "shared-assembly-names";

    public override ParserTrickLayer Layer => ParserTrickLayer.Loader;

    public override void Apply(ImageEditor image)
    {
        var name = image.AddString(new string('n', Length));
        for (var at = 0u; at < Count; at++)
            image.Add(new AssemblyReferenceRow(0, 0, 0, 0, 0, 0, name + at, 0, 0));
    }
}
