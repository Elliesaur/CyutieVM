namespace CyutieVM.Core.Compile.ParserTricks.Loader;

/// <summary>Gives the metadata a Windows Runtime version. Readers of it then look for an mscorlib reference.</summary>
internal sealed class RuntimeVersion : ImageTrick
{
    private const string Version = "WindowsRuntime 1.4;CLR v4.0.30319";

    public override string Name => "runtime-version";

    public override ParserTrickLayer Layer => ParserTrickLayer.Loader;

    public override void Apply(ImageEditor image)
    {
        image.Metadata.VersionString = Version;

        // The text follows the signature, the version and the length at the root of the metadata.
        image.OfferBytes(facts => facts.Bytes(16, Version.Length));
    }
}
