using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.ControlFlow;

namespace CyutieVM.Core.Select.Instructions;

/// <summary>Reads which references a block dereferences only after the program tested them.</summary>
internal static class GuardedReferences
{
    /// <summary>
    ///     Returns why a block may dereference an untested reference. A <see langword="null" /> result means there is
    ///     no such reason.
    /// </summary>
    public static string? GetNotTestedReason(Block block, IReadOnlyCollection<Block> island)
    {
        if (TestedOnEntry(block, island, out var tested) is { } why) return why;

        // A store anywhere in the handler is refused because its order against the use cannot be decided.
        foreach (var other in island)
        foreach (var instruction in BlockInstructions.Of(other))
            if (Written(instruction) is { } written && tested.Contains(written))
                return $"the handler writes local {written} after testing it";

        foreach (var instruction in BlockInstructions.Of(block))
            if (!IsTestedRead(instruction, tested))
                return $"it reads an untested reference from {instruction.OpCode.Code}";

        return null;
    }

    private static string? TestedOnEntry(
        Block block,
        IReadOnlyCollection<Block> island,
        out HashSet<int> tested)
    {
        tested = [];

        var predecessors = block.Predecessors.ToList();
        if (predecessors.Count != 1) return $"it has {predecessors.Count} predecessors instead of one";

        var predecessor = predecessors[0];
        if (!island.Contains(predecessor)) return "its predecessor is outside the handler";

        // Flattened statements put each branch before its operand. The whole block must therefore be walked.
        CilInstruction? test = null;
        HashSet<int> read = [];
        foreach (var instruction in BlockInstructions.Of(predecessor))
        {
            if (instruction.OpCode.Code is CilCode.Brfalse or CilCode.Brfalse_S)
            {
                if (test is not null) return "its predecessor tests null more than once";

                test = instruction;

                continue;
            }

            if (instruction.IsLdloc())
            {
                read.Add(instruction.GetLocalVariableIndex());

                continue;
            }

            return $"its predecessor also holds {instruction.OpCode.Code}";
        }

        if (test is null) return "its predecessor holds no test against null";
        if (read.Count != 1) return $"its predecessor reads {read.Count} locals instead of one";

        // brfalse branches on zero. Only the fall through edge has a reference that is not null.
        if (test.Operand is ICilLabel target && target.Offset == block.Offset)
            return "it is the edge the test takes when the reference is null";

        tested.Add(read.Single());

        return null;
    }

    private static bool IsTestedRead(CilInstruction instruction, IReadOnlySet<int> tested)
    {
        if (instruction.IsLdloc()) return tested.Contains(instruction.GetLocalVariableIndex());

        // A call is allowed because the raise analysis reads the callee itself.
        return !instruction.IsLdarg() && instruction.OpCode.Code is not (CilCode.Ldfld or CilCode.Ldflda
            or CilCode.Ldsfld or CilCode.Ldsflda or CilCode.Ldelem or CilCode.Ldelem_Ref or CilCode.Ldelema
            or CilCode.Ldarga or CilCode.Ldarga_S or CilCode.Ldloca or CilCode.Ldloca_S
            or CilCode.Ldnull or CilCode.Ldobj or CilCode.Ldind_Ref or CilCode.Ldstr);
    }

    private static int? Written(CilInstruction instruction)
    {
        if (instruction.IsStloc() || instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S)
            return instruction.GetLocalVariableIndex();

        return null;
    }
}
