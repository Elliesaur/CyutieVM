using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Adds an interface with no type to an unused type.</summary>
internal sealed class MissingInterface : ImageTrick
{
    public override string Name => "missing-interface";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override bool KeepsReflection => false;

    public override void Apply(ImageEditor image)
    {
        image.Insert(new InterfaceImplementationRow(image.AddType(), 0), row => row.Class);
    }
}
