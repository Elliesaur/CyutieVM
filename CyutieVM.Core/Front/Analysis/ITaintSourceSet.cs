using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Front.Analysis;

internal interface ITaintSourceSet
{
    bool TryClassify(CilInstruction instruction, out TaintSourceKind kind);
}
