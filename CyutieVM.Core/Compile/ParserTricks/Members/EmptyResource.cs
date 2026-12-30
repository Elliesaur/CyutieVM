using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>
///     Adds an empty resource. A library that saves the file takes it for a copy of the first resource and gives it
///     that content.
/// </summary>
internal sealed class EmptyResource : ImageTrick
{
    public override string Name => "empty-resource";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Prepare(ModuleEditor module)
    {
        var like = module.FindOwners().FirstOrDefault()?.Name?.ToString();
        if (like is null) return;

        module.Module.Resources.Add(new ManifestResource(
            module.DrawName(like), ManifestResourceAttributes.Private, new DataSegment([])));
    }

    public override void Apply(ImageEditor image)
    {
        var row = (uint)image.Rows<ManifestResourceRow>().Count;
        if (row > 0) image.OfferBytes(facts => facts.Row(new MetadataToken(TableIndex.ManifestResource, row)));
    }
}
