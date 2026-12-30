using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Gives every switch index a slot of its own to be read from.</summary>
internal static class SwitchIndexNormalization
{
    public static void Apply(CilMethodBody body, ModuleDefinition module)
    {
        var instructions = body.Instructions;
        CilLocalVariable? index = null;

        // The terminator cannot use a computed index or a local kept in memory. The store replaces the switch
        // instruction so that branches to it still store the index.
        for (var i = instructions.Count - 1; i >= 0; i--)
        {
            var dispatch = instructions[i];
            if (dispatch.OpCode.Code != CilCode.Switch || IsStoredJustBefore(body, i)) continue;

            // All switches can share one slot because each stores it just before reading it.
            index ??= body.Declare(new CilLocalVariable(module.CorLibTypeFactory.Int32));

            var targets = dispatch.Operand;
            dispatch.Become(CilOpCodes.Stloc, index);
            instructions.Insert(i + 1, new CilInstruction(CilOpCodes.Ldloc, index));
            instructions.Insert(i + 2, new CilInstruction(CilOpCodes.Switch, targets));
        }

        if (index is not null) instructions.CalculateOffsets();
    }

    // A slot used only by switches marks a body as already rewritten. A local of the program is also used elsewhere.
    private static bool IsStoredJustBefore(CilMethodBody body, int at)
    {
        var instructions = body.Instructions;
        if (at < 2 || instructions[at - 1].Operand is not CilLocalVariable slot
                   || !instructions[at - 1].IsLdloc() || !instructions[at - 2].IsStloc()
                   || !ReferenceEquals(instructions[at - 2].Operand, slot))
            return false;

        for (var named = 0; named < instructions.Count; named++)
        {
            if (!ReferenceEquals(instructions[named].Operand, slot)) continue;

            var read = instructions[named].IsLdloc() && named + 1 < instructions.Count
                                                     && instructions[named + 1].OpCode.Code == CilCode.Switch;
            var stored = instructions[named].IsStloc() && named + 2 < instructions.Count
                                                       && instructions[named + 2].OpCode.Code == CilCode.Switch;
            if (!read && !stored) return false;
        }

        return true;
    }
}
