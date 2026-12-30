using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Compile.Builder;

/// <summary>Writes the choice between a thread's own frames and the shared band.</summary>
internal static class BandSelection
{
    /// <summary>Leaves the result of the executed branch on the stack.</summary>
    public static void Emit(
        CilInstructionCollection il, Action pushAt, Action pushBound, Action below, Action above)
    {
        var inFrames = new CilInstruction(CilOpCodes.Nop);
        var chosen = new CilInstruction(CilOpCodes.Nop);

        pushAt();
        pushBound();
        il.Add(CilOpCodes.Blt, inFrames.CreateLabel());

        above();
        il.Add(CilOpCodes.Br, chosen.CreateLabel());

        il.Add(inFrames);
        below();

        il.Add(chosen);
    }
}
