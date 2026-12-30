using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Patterns;

namespace CyutieVM.Core.Front.Cil;

/// <summary>The producers of the operands of each instruction in a body.</summary>
internal sealed class StackOperands
{
    private readonly Dictionary<CilInstruction, CilInstruction?[]> _taken;

    private StackOperands(Dictionary<CilInstruction, CilInstruction?[]> taken)
    {
        _taken = taken;
    }

    public static StackOperands Of(CilMethodBody body)
    {
        var stack = LiftedBody.Of(body).Stack;
        Dictionary<CilInstruction, CilInstruction?[]> taken = new(ReferenceEqualityComparer.Instance);
        foreach (var instruction in body.Instructions)
        {
            if (stack.Pops(instruction) is not (> 0 and var count)) continue;

            var made = new CilInstruction?[count];
            for (var depth = count - 1; depth >= 0; depth--) made[count - 1 - depth] = stack.Find(instruction, depth);
            taken[instruction] = made;
        }

        return new StackOperands(taken);
    }

    /// <summary>
    ///     Returns the producers of an instruction's operands with the deepest first. An entry is <c>null</c> where no
    ///     single instruction made the value.
    /// </summary>
    public IReadOnlyList<CilInstruction?> ProducersOf(CilInstruction instruction)
    {
        return _taken.TryGetValue(instruction, out var made) ? made : [];
    }
}
