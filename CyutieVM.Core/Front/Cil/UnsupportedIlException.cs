using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Front.Cil;

internal sealed class UnsupportedIlException : NotSupportedException
{
    public UnsupportedIlException(CilInstruction? instruction, string reason)
        : base(reason)
    {
        Instruction = instruction;
    }

    public UnsupportedIlException(CilInstruction? instruction, string reason, Exception cause)
        : base(reason, cause)
    {
        Instruction = instruction;
    }

    public CilInstruction? Instruction { get; }

    public MethodDefinition? Method { get; init; }
}
