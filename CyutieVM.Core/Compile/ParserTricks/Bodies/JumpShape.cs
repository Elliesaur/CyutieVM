using AsmResolver;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Compile.ParserTricks.Bodies;

/// <summary>The long branch to the next instruction. The runtime ignores it.</summary>
internal static class JumpShape
{
    public const int Length = 5;

    /// <summary>The difference between the opcodes of a short branch and its long form.</summary>
    private const int ToLong = CilCode.Br - CilCode.Br_S;

    /// <summary>Returns the offset of every such branch in the code of a method.</summary>
    public static IReadOnlySet<int> FindIdle(byte[] code)
    {
        return new CilDisassembler(new DataSegment(code).CreateReader()).ReadInstructions()
            .Where(IsIdle)
            .Select(instruction => instruction.Offset)
            .ToHashSet();
    }

    public static void Widen(CilInstructionCollection code)
    {
        bool isDone;
        do
        {
            code.CalculateOffsets();
            isDone = true;
            foreach (var instruction in code)
            {
                if (instruction.OpCode.OperandType is not CilOperandType.ShortInlineBrTarget
                    || instruction.Operand is not ICilLabel target
                    || target.Offset - instruction.Offset - instruction.Size is >= sbyte.MinValue and <= sbyte.MaxValue)
                    continue;

                instruction.OpCode = instruction.OpCode.Code is CilCode.Leave_S
                    ? CilOpCodes.Leave
                    : CilOpCodes.SingleByteOpCodes[(int)instruction.OpCode.Code + ToLong];
                isDone = false;
            }
        } while (!isDone);
    }

    public static void Retarget(CilInstruction instruction, CilInstruction from, ICilLabel to)
    {
        if (instruction.Operand is ICilLabel label && label.Offset == from.Offset) instruction.Operand = to;
        if (instruction.Operand is not IList<ICilLabel> labels) return;

        for (var at = 0; at < labels.Count; at++)
            if (labels[at].Offset == from.Offset)
                labels[at] = to;
    }

    private static bool IsIdle(CilInstruction instruction)
    {
        return instruction.OpCode.Code is CilCode.Br && instruction.Operand is ICilLabel target
                                                     && target.Offset == instruction.Offset + Length;
    }
}
