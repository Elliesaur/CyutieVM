using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Front.Cil.Extensions;

internal static class CilInstructionExtensions
{
    public static IEnumerable<ICilLabel> Labels(this CilInstruction instruction)
    {
        return instruction.Operand switch
        {
            ICilLabel label => [label],
            IEnumerable<ICilLabel> labels => labels,
            _ => []
        };
    }

    public static void Become(this CilInstruction instruction, CilOpCode opCode, object? operand)
    {
        instruction.OpCode = opCode;
        instruction.Operand = operand;
    }

    public static void BecomeValueLoad(this CilInstruction address)
    {
        var opCode = address.OpCode.Code switch
        {
            CilCode.Ldloca or CilCode.Ldloca_S => CilOpCodes.Ldloc,
            CilCode.Ldarga or CilCode.Ldarga_S => CilOpCodes.Ldarg,
            _ => throw new ArgumentException($"{address} loads no local's or argument's address.", nameof(address))
        };
        address.Become(opCode, address.Operand);
    }
}
