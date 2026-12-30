using CyutieVM.Core.EGraph;

namespace CyutieVM.Core.Compile.Residue;

/// <summary>One equality a run tests between a computed value and a constant.</summary>
internal sealed record ComparedPair(EClassId Value, long Constant, int Width);
