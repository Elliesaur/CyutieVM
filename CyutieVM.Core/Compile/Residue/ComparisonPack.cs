using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Compile.Residue;

internal sealed record ComparisonPack(EClassId State, Value Constant, int Count);
