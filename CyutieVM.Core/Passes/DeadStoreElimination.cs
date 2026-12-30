using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Ssa;
using Echo.Ast;

namespace CyutieVM.Core.Passes;

internal sealed class DeadStoreElimination : IPass
{
    public string Name => "DeadStoreElimination";

    public bool Run(EchoCfg cfg, SsaContext ssa)
    {
        var changed = false;

        foreach (var block in cfg.Blocks)
        {
            IReadOnlyDictionary<CilInstruction, CilInstruction> receiverLoad = FieldStoreReceivers(block);
            var ordered = block.OrderedInstructions().ToList();

            for (var i = 0; i < ordered.Count; i++)
            {
                var s1 = ordered[i];
                if (s1.OpCode.Code != CilCode.Stfld) continue;
                if (!TryLocation(s1, receiverLoad, ssa, out var root1, out var field1))
                    continue;

                // The scan for the overwriting store stops at the first instruction that could read, escape, fault or
                // transfer control.
                for (var j = i + 1; j < ordered.Count; j++)
                {
                    var between = ordered[j];

                    if (between.OpCode.Code == CilCode.Stfld)
                    {
                        // A store to any other location could alias and ends the scan.
                        if (TryLocation(between, receiverLoad, ssa, out var root2, out var field2)
                            && ReferenceEquals(root1, root2)
                            && field1 == field2
                            &&
                            !ssa.IsDeadStore(
                                s1))
                        {
                            ssa.MarkDeadStore(s1);
                            changed = true;
                        }

                        break;
                    }

                    if (!IsPureBetween(between))
                        break;
                }
            }
        }

        return changed;
    }

    private static bool TryLocation(
        CilInstruction store,
        IReadOnlyDictionary<CilInstruction, CilInstruction> receiverLoad,
        SsaContext ssa,
        out SsaValue? root,
        out FieldId field)
    {
        root = null;
        field = default;

        if (!FieldId.TryFromOperand(store, out var f)) return false;
        if (!receiverLoad.TryGetValue(store, out var load)) return false;
        if (ssa.ReachingDefinition(load) is not { } definition) return false;

        root = definition;
        field = f;
        return true;
    }

    private static bool IsPureBetween(CilInstruction ins)
    {
        if (ins.IsLdcI4() || ins.IsLdarg() || ins.IsLdloc() || ins.IsStloc() || ins.IsStarg()) return true;

        return ins.OpCode.Code switch
        {
            CilCode.Nop or CilCode.Dup or CilCode.Pop => true,

            CilCode.Ldc_I8 or CilCode.Ldc_R4 or CilCode.Ldc_R8 => true,

            CilCode.Add or CilCode.Sub or CilCode.Mul
                or CilCode.And or CilCode.Or or CilCode.Xor
                or CilCode.Shl or CilCode.Shr or CilCode.Shr_Un
                or CilCode.Neg or CilCode.Not => true,

            CilCode.Ceq or CilCode.Cgt or CilCode.Cgt_Un or CilCode.Clt or CilCode.Clt_Un => true,

            CilCode.Conv_I or CilCode.Conv_I1 or CilCode.Conv_I2 or CilCode.Conv_I4 or CilCode.Conv_I8
                or CilCode.Conv_U or CilCode.Conv_U1 or CilCode.Conv_U2 or CilCode.Conv_U4 or CilCode.Conv_U8
                or CilCode.Conv_R4 or CilCode.Conv_R8 or CilCode.Conv_R_Un => true,

            // Everything else is presumed to observe, escape, fault or transfer control.
            _ => false
        };
    }

    private static Dictionary<CilInstruction, CilInstruction> FieldStoreReceivers(Block block)
    {
        var map = new Dictionary<CilInstruction, CilInstruction>();
        foreach (var statement in block.Statements)
        foreach (var expression in statement.GetAllNodes().OfType<InstructionExpression<CilInstruction>>())
        {
            if (expression.Instruction.OpCode.Code != CilCode.Stfld) continue;
            if (expression.Arguments.Count >= 1
                && expression.Arguments[0] is InstructionExpression<CilInstruction> receiver)
                map[expression.Instruction] = receiver.Instruction;
        }

        return map;
    }
}
