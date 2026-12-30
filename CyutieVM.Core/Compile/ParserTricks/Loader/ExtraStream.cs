using AsmResolver.PE.DotNet.Metadata;

namespace CyutieVM.Core.Compile.ParserTricks.Loader;

/// <summary>Adds a stream to the metadata that the runtime never looks for.</summary>
internal sealed class ExtraStream : ImageTrick
{
    private const int Length = 8;

    private readonly string _stream;
    private readonly bool _isFirst;

    public ExtraStream(string name, string stream, bool isFirst)
    {
        Name = name;
        _stream = stream;
        _isFirst = isFirst;
    }

    public override string Name { get; }

    public override ParserTrickLayer Layer => ParserTrickLayer.Loader;

    public override void Apply(ImageEditor image)
    {
        var content = new byte[Length];
        image.Random.NextBytes(content);
        var added = new CustomMetadataStream(_stream, content);
        image.Metadata.Streams.Insert(_isFirst ? 0 : image.Metadata.Streams.Count, added);
        image.OfferBytes(facts => facts.Stream(added, Length));
    }
}
