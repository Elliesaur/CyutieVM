using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Adds a chain of types that are each nested in the one before.</summary>
internal sealed class NestedTypes : ImageTrick
{
    private readonly int _depth;

    public NestedTypes(string name, int depth)
    {
        Name = name;
        _depth = depth;
    }

    public override string Name { get; }

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override string Slot => "nested-types";

    public override void Apply(ImageEditor image)
    {
        var outer = image.AddType();
        for (var at = 1; at < _depth; at++)
        {
            var inner = image.AddType(TypeAttributes.NestedPrivate);
            image.Add(new NestedClassRow(inner, outer));
            outer = inner;
        }
    }
}
