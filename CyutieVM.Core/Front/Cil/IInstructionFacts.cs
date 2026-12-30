using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Ssa;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Describes what a CIL instruction writes.</summary>
internal interface IInstructionFacts
{
    bool TryGetWrittenSlot(CilInstruction instruction, out SsaVariable slot);

    /// <summary>
    ///     Determines whether the instruction writes any variable. Variables that are no CIL slot count too.
    /// </summary>
    bool WritesAnyVariable(CilInstruction instruction);
}
