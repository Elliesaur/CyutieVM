using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Loader;

/// <summary>
///     Adds module rows until the type of an attribute takes four bytes. A reader that leaves that table out of the
///     column width reads every later table from the wrong place.
/// </summary>
internal sealed class ModuleRows : ImageTrick
{
    /// <summary>The rows an index with three bits for its table can count in two bytes.</summary>
    private const int Narrow = 1 << 13;

    public override string Name => "module-rows";

    public override ParserTrickLayer Layer => ParserTrickLayer.Loader;

    public override void Apply(ImageEditor image)
    {
        for (var at = image.Rows<ModuleDefinitionRow>().Count; at < Narrow; at++)
            image.Add(new ModuleDefinitionRow(0, 0, 0, 0, 0));
    }
}
