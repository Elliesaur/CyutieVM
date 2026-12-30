using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Front.Cil;

namespace CyutieVM.Core.Compile.Builder;

/// <summary>Rewrites a shape's body with a block and local order chosen from the build seed.</summary>
internal static class ShapeTransformer
{
    private const ulong LocalsStream = 1;

    private const ulong BlocksStream = 2;

    public static void Rearrange(CilMethodBody body, ulong seed)
    {
        // Expanded first because moving blocks changes branch distances.
        body.Instructions.ExpandMacros();

        Renumber(body, seed);
        Reorder(body, seed);

        body.Instructions.CalculateOffsets();
        body.Instructions.OptimizeMacros();
    }

    private static void Renumber(CilMethodBody body, ulong seed)
    {
        var locals = body.LocalVariables.ToArray();
        if (locals.Length < 2) return;

        var order = ShuffledOrder(seed, LocalsStream, locals.Length);
        body.LocalVariables.Clear();
        foreach (var index in order) body.LocalVariables.Add(locals[index]);
    }

    private static void Reorder(CilMethodBody body, ulong seed)
    {
        var il = body.Instructions;
        il.CalculateOffsets();

        var blocks = Split(il);
        if (blocks.Count < 3) return;

        for (var i = 0; i < blocks.Count - 1; i++)
        {
            var last = blocks[i][^1];
            if (CilFlow.FallsThrough(last))
                blocks[i].Add(new CilInstruction(CilOpCodes.Br,
                    new CilInstructionLabel(blocks[i + 1][0])));
        }

        var order = ShuffledOrder(seed, BlocksStream, blocks.Count - 1);

        il.Clear();
        foreach (var instruction in blocks[0]) il.Add(instruction);
        foreach (var index in order)
        foreach (var instruction in blocks[index + 1])
            il.Add(instruction);
    }

    private static List<List<CilInstruction>> Split(CilInstructionCollection il)
    {
        var leaders = new HashSet<int> { 0 };
        for (var i = 0; i < il.Count; i++)
        {
            var instruction = il[i];
            foreach (var target in CilFlow.Targets(instruction))
            {
                var at = il.GetIndexByOffset(target);
                if (at < 0)
                    throw new ArgumentException(
                        $"A branch targets offset {target:X4}. No instruction in this body starts there.",
                        nameof(il));

                leaders.Add(at);
            }

            if ((!CilFlow.FallsThrough(instruction) || instruction.IsConditionalBranch()) && i + 1 < il.Count)
                leaders.Add(i + 1);
        }

        var blocks = new List<List<CilInstruction>>();
        var current = new List<CilInstruction>();
        for (var i = 0; i < il.Count; i++)
        {
            if (i > 0 && leaders.Contains(i) && current.Count > 0)
            {
                blocks.Add(current);
                current = [];
            }

            current.Add(il[i]);
        }

        if (current.Count > 0) blocks.Add(current);
        return blocks;
    }

    private static int[] ShuffledOrder(ulong seed, ulong stream, int count)
    {
        var order = Enumerable.Range(0, count).ToArray();
        new SeededRandom(seed, stream).Shuffle<int>(order);

        return order;
    }
}
