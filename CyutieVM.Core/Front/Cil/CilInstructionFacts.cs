using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Ssa;
using Echo.Code;
using Echo.Platforms.AsmResolver;

namespace CyutieVM.Core.Front.Cil;

internal sealed class CilInstructionFacts : IInstructionFacts
{
    private readonly CilArchitecture _architecture;

    public CilInstructionFacts(CilMethodBody methodBody)
    {
        _architecture = new CilArchitecture(methodBody);
    }

    public bool TryGetWrittenSlot(CilInstruction instruction, out SsaVariable slot)
    {
        var writes = _architecture.GetWrittenVariables(in instruction);
        if (writes.Count == 0)
        {
            slot = default;
            return false;
        }

        switch (writes[0])
        {
            case CilVariable local:
                slot = new SsaVariable(false, local.Variable.Index);
                return true;
            case CilParameter parameter:
                slot = new SsaVariable(true, parameter.Parameter.Index);
                return true;
            default:
                slot = default;
                return false;
        }
    }

    public bool WritesAnyVariable(CilInstruction instruction)
    {
        return _architecture.GetWrittenVariables(in instruction).Count > 0;
    }
}
