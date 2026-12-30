namespace CyutieVM.Core.Compile.ParserTricks;

internal enum ParserTrickLayer
{
    /// <summary>The headers, streams and tables a reader needs to open the file.</summary>
    Loader,

    Members,

    Handlers,

    Bodies
}
