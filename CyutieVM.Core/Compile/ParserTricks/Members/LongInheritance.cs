using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Adds a chain of types that each derive from the one before.</summary>
internal sealed class LongInheritance : ImageTrick
{
    private const int Length = 5000;

    public override string Name => "long-inheritance";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override bool KeepsReflection => false;

    public override void Apply(ImageEditor image)
    {
        var last = image.AddType();
        for (var at = 1; at < Length; at++)
            last = image.AddType(extends: image.Encode(CodedIndex.TypeDefOrRef, TableIndex.TypeDef, last));
    }
}
