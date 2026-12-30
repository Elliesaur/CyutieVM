using System.Text;

namespace CyutieVM.Core.Compile.ParserTricks.Loader;

/// <summary>Adds a type whose namespace has more parts than a reader can build a tree of.</summary>
internal sealed class DeepNamespace : ImageTrick
{
    private const int Parts = 100000;

    public override string Name => "deep-namespace";

    public override ParserTrickLayer Layer => ParserTrickLayer.Loader;

    public override void Apply(ImageEditor image)
    {
        var ns = new StringBuilder().Insert(0, "a.", Parts).Append('a').ToString();
        image.AddType(ns: image.AddString(ns));
    }
}
