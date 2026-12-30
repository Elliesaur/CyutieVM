using AsmResolver;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Compile.ParserTricks.Bodies;

/// <summary>Adds a method the program never calls by name. A reader or a decompiler fails on its body.</summary>
internal sealed class UnusedBody : ImageTrick
{
    private readonly Action<CodeWriter, ImageEditor, int> _write;
    private readonly Func<long, long>? _result;

    public UnusedBody(
        string name, ParserTrickLayer layer, Action<CodeWriter, ImageEditor, int> write,
        Func<long, long>? result = null)
    {
        _result = result;
        Name = name;
        Layer = layer;
        _write = write;
    }

    public override string Name { get; }

    public override ParserTrickLayer Layer { get; }

    public override OfferKind? Gives => _result is null ? null : OfferKind.Results;

    public override void Apply(ImageEditor image)
    {
        image.AddType();
        var code = new CodeWriter();
        _write(code, image, image.GetNextMethod());
        var method = image.AddStaticMethod(code.CreateBody().ToReference());
        if (_result is not null) image.Offer(new MetadataToken(TableIndex.Method, method), _result);
    }
}
