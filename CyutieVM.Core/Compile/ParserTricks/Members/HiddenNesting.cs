using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Nests a type of the program in itself in a row the search of the runtime never reaches.</summary>
internal sealed class HiddenNesting : ImageTrick
{
    /// <summary>The first type after the global one.</summary>
    private const uint FirstType = 2;

    public override string Name => "hidden-nesting";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Apply(ImageEditor image)
    {
        // The search can miss the row before the hidden one. Rows of unused types go between it and the real ones.
        var outer = image.AddType();
        for (var at = 0; at < 2; at++)
            image.Add(new NestedClassRow(image.AddType(TypeAttributes.NestedPrivate), outer));

        image.Add(new NestedClassRow(FirstType, FirstType));
    }
}
