namespace CyutieVM.Core.Compile.Shaping.Blocks;

/// <summary>What a build copied of a program.</summary>
/// <param name="Unrolled">How many loops are written out and gone.</param>
/// <param name="Copied">How many loops have more than one copy.</param>
/// <param name="Paths">How many places pick one of several copies at run time.</param>
internal readonly record struct CodeCopies(int Unrolled, int Copied, int Paths);
