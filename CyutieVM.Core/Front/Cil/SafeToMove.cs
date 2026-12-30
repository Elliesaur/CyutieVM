using AsmResolver.PE.DotNet.Cil;
using Echo;
using Echo.Code;
using Echo.Platforms.AsmResolver;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Classifies instructions as Echo does but treats reads of variables and memory as impure.</summary>
internal sealed class SafeToMove : IPurityClassifier<CilInstruction>
{
    private readonly CilPurityClassifier _inner = new();

    public Trilean IsPure(in CilInstruction instruction)
    {
        return instruction.IsLdloc() || instruction.IsLdarg() || instruction.OpCode.Code is
            CilCode.Ldelem or CilCode.Ldelem_I1 or CilCode.Ldelem_U1 or CilCode.Ldelem_I2 or CilCode.Ldelem_U2
            or CilCode.Ldelem_I4 or CilCode.Ldelem_U4 or CilCode.Ldelem_I8 or CilCode.Ldelem_I or CilCode.Ldelem_R4
            or CilCode.Ldelem_R8 or CilCode.Ldelem_Ref
            or CilCode.Ldind_I1 or CilCode.Ldind_U1 or CilCode.Ldind_I2 or CilCode.Ldind_U2 or CilCode.Ldind_I4
            or CilCode.Ldind_U4 or CilCode.Ldind_I8 or CilCode.Ldind_I or CilCode.Ldind_R4 or CilCode.Ldind_R8
            or CilCode.Ldind_Ref or CilCode.Ldobj
            ? false
            : _inner.IsPure(in instruction);
    }
}
