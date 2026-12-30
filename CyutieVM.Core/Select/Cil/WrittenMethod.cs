using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Select.Cil;

internal sealed record WrittenMethod(
    IReadOnlyList<CilInstruction> Instructions,
    IReadOnlyList<CilLocalVariable> Locals);
