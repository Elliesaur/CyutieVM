using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Gives an unused type an event list past the end of its table.</summary>
internal sealed class MissingEvents : ImageTrick
{
    private const uint Missing = 0x7FF0;

    public override string Name => "missing-events";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Apply(ImageEditor image)
    {
        image.Insert(new EventMapRow(image.AddType(), Missing), row => row.Parent);
    }
}
