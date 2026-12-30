namespace CyutieVM.Core.Compile.ParserTricks;

/// <summary>One value of a parser trick in a finished image.</summary>
/// <param name="Taken">The token or the place in the metadata that the engine is given.</param>
/// <param name="Numbers">What the engine then mixes into its reading.</param>
internal sealed record TrickValue(long Taken, IReadOnlyList<ulong> Numbers);
