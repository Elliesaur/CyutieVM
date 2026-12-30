using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Adds an exported type that is nested in itself.</summary>
internal sealed class LoopingExport : ImageTrick
{
    public override string Name => "looping-export";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Apply(ImageEditor image)
    {
        var self = (uint)image.Rows<ExportedTypeRow>().Count + 1;
        image.Add(new ExportedTypeRow(
            TypeAttributes.NestedPublic,
            0,
            image.AddName(),
            0,
            image.Encode(CodedIndex.Implementation, TableIndex.ExportedType, self)));
    }
}
