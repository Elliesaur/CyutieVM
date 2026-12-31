namespace CyutieVM.Core.Compile.ParserTricks.Loader;

/// <summary>
///     Gives the .NET header a size larger than its own. The runtime only refuses a smaller one. A tool that expects
///     the exact size does not take the file for a .NET one.
/// </summary>
internal sealed class HeaderSize : ImageTrick
{
    private const int RealSize = 72;

    public override string Name => "header-size";

    public override ParserTrickLayer Layer => ParserTrickLayer.Loader;

    public override void Apply(ImageEditor image)
    {
        var size = (uint)image.Random.Next(RealSize + 1, int.MaxValue);
        image.AfterLayout(file => file.Patch(file.Directory.Rva, BitConverter.GetBytes(size)));
        image.OfferBytes(facts => facts.HeaderSize(size));
    }
}
