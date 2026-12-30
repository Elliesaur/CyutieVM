namespace CyutieVM.Core.Compile.Residue;

/// <summary>A run of tests that looks absorbable but is not.</summary>
internal sealed record ChainRefusal(long Block, string Reason);
