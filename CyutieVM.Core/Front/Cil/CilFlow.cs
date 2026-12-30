using AsmResolver.PE.DotNet.Cil;
using Echo.ControlFlow;
using Echo.ControlFlow.Construction;
using Echo.Platforms.AsmResolver;

namespace CyutieVM.Core.Front.Cil;

internal static class CilFlow
{
    public static bool FallsThrough(CilInstruction instruction)
    {
        if (OnlyFallsThrough(instruction)) return true;

        foreach (var successor in Of(instruction))
            if (successor.EdgeType is ControlFlowEdgeType.FallThrough)
                return true;

        return false;
    }

    public static bool IsPlain(CilInstruction instruction)
    {
        return instruction.OpCode.FlowControl is CilFlowControl.Next or CilFlowControl.Call;
    }

    public static bool IsPrefix(CilInstruction instruction)
    {
        return instruction.OpCode.FlowControl is CilFlowControl.Meta;
    }

    public static bool IsSequential(CilOpCode code)
    {
        return code.FlowControl is CilFlowControl.Next or CilFlowControl.Meta or CilFlowControl.Break;
    }

    public static bool OnlyFallsThrough(CilInstruction instruction)
    {
        return instruction.OpCode.FlowControl is CilFlowControl.Next or CilFlowControl.Call or CilFlowControl.Meta
                   or CilFlowControl.Break
               && instruction.OpCode.Code is not CilCode.Jmp;
    }

    public static IEnumerable<int> Targets(CilInstruction instruction)
    {
        if (OnlyFallsThrough(instruction)) yield break;

        foreach (var successor in Of(instruction))
            if (successor.EdgeType is not ControlFlowEdgeType.FallThrough)
                yield return (int)successor.DestinationAddress;
    }

    public static HashSet<int> TargetSet(IEnumerable<CilInstruction> code)
    {
        HashSet<int> targets = [];
        foreach (var instruction in code)
        foreach (var target in Targets(instruction))
            targets.Add(target);

        return targets;
    }

    /// <summary>Returns the offsets between each backward branch and its target.</summary>
    public static IReadOnlyList<OffsetRange> Loops(IEnumerable<CilInstruction> code)
    {
        List<OffsetRange> loops = [];
        foreach (var instruction in code)
        foreach (var target in Targets(instruction))
            if (target <= instruction.Offset)
                loops.Add(new OffsetRange(target, instruction.Offset));

        return loops;
    }

    /// <summary>
    ///     Returns the positions control can reach from a position with branch targets before the fall-through.
    /// </summary>
    public static IReadOnlyList<int> Positions(IList<CilInstruction> code, int at)
    {
        // This fast path covers almost every instruction.
        if (OnlyFallsThrough(code[at])) return at + 1 < code.Count ? [at + 1] : [];

        List<int> positions = [];
        foreach (var successor in Of(code[at]))
            if (code.GetIndexByOffset((int)successor.DestinationAddress) is >= 0 and var position)
                positions.Add(position);

        return positions;
    }

    /// <summary>Returns the index a label refers to. Returns -1 if it refers to none.</summary>
    public static int IndexOf(IList<CilInstruction> code, ICilLabel label)
    {
        if (label is CilInstructionLabel { Instruction: { } named })
            for (var at = 0; at < code.Count; at++)
                if (ReferenceEquals(code[at], named))
                    return at;

        return code.GetIndexByOffset(label.Offset);
    }

    private static List<SuccessorInfo> Of(CilInstruction instruction)
    {
        List<SuccessorInfo> successors = [];
        CilStaticSuccessorResolver.Instance.GetSuccessors(instruction, successors);

        return successors;
    }
}
