using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Nests the global type in itself.</summary>
internal sealed class NestedModule : ImageTrick
{
    public override string Name => "nested-module";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Apply(ImageEditor image)
    {
        // The runtime refuses this in a module whose global type has methods.
        if (image.Rows<TypeDefinitionRow>()[1].MethodList > 1) return;

        image.Insert(new NestedClassRow(1, 1), row => row.NestedClass);

        // The rows are sorted by the nested type and no type comes before the global one.
        image.OfferBytes(facts => facts.Row(new MetadataToken(TableIndex.NestedClass, 1)));
    }
}
