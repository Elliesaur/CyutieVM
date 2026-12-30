using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil;

namespace CyutieVM.Core.Generate.Emit.Analysis;

/// <summary>Removes instructions that compute nothing from finished bodies.</summary>
internal static class CompactBodies
{
    public static void Compact(IEnumerable<TypeDefinition> declared)
    {
        foreach (var method in declared.SelectMany(type => type.Methods))
            if (method.CilMethodBody is { } body)
                Compact(body);
    }

    private static void Compact(CilMethodBody body)
    {
        var code = body.Instructions;
        code.ExpandMacros();

        var named = Named(body);
        Removed(code, Stacked(body, named));
        Removed(code, Folded(code, named));
        Removed(code, Negated(code, named));
        Removed(code, Branched(code, named));
        Removed(code, Unlabelled(body));
        Unused(body);

        code.OptimizeMacros();
    }

    private static HashSet<CilInstruction> Stacked(CilMethodBody body, HashSet<CilInstruction> named)
    {
        var code = body.Instructions;
        var writes = new Dictionary<CilLocalVariable, int>(ReferenceEqualityComparer.Instance);
        var reads = new Dictionary<CilLocalVariable, int>(ReferenceEqualityComparer.Instance);
        var addressed = new HashSet<CilLocalVariable>(ReferenceEqualityComparer.Instance);
        foreach (var instruction in code)
        {
            if (instruction.Operand is not CilLocalVariable local) continue;

            if (instruction.OpCode.Code is CilCode.Stloc) writes[local] = writes.GetValueOrDefault(local) + 1;
            else if (instruction.OpCode.Code is CilCode.Ldloc) reads[local] = reads.GetValueOrDefault(local) + 1;
            else addressed.Add(local);
        }

        var gone = new HashSet<CilInstruction>(ReferenceEqualityComparer.Instance);
        for (var at = 1; at + 1 < code.Count; at++)
        {
            var write = code[at];
            var read = code[at + 1];
            if (write.OpCode.Code is not CilCode.Stloc || read.OpCode.Code is not CilCode.Ldloc) continue;
            if (write.Operand is not CilLocalVariable local || !ReferenceEquals(read.Operand, local)) continue;
            if (writes[local] != 1 || reads[local] != 1 || addressed.Contains(local)) continue;
            if (named.Contains(write) || named.Contains(read) || !IsLiveAfter(local, code[at - 1])) continue;

            gone.Add(write);
            gone.Add(read);
            at++;
        }

        return gone;
    }

    private static bool IsLiveAfter(CilLocalVariable local, CilInstruction before)
    {
        switch (local.VariableType.ElementType)
        {
            case ElementType.I8:
            case ElementType.U8:
            case ElementType.Object:
            case ElementType.String:
            case ElementType.Class:
            case ElementType.SzArray:
            case ElementType.Array:
                return true;

            case ElementType.Boolean:
            case ElementType.I1:
            case ElementType.U1:
            case ElementType.I2:
            case ElementType.U2:
            case ElementType.I4:
            case ElementType.U4:
                return before.OpCode.Code is CilCode.Ceq or CilCode.Clt or CilCode.Clt_Un or CilCode.Cgt
                    or CilCode.Cgt_Un;

            default:
                return false;
        }
    }

    private static HashSet<CilInstruction> Folded(IList<CilInstruction> code, HashSet<CilInstruction> named)
    {
        var gone = new HashSet<CilInstruction>(ReferenceEqualityComparer.Instance);
        for (var at = 0; at + 1 < code.Count; at++)
        {
            var literal = code[at];
            var conversion = code[at + 1];
            if (literal.OpCode.Code is not CilCode.Ldc_I8 || named.Contains(conversion)) continue;

            switch (conversion.OpCode.Code)
            {
                case CilCode.Conv_I4:
                case CilCode.Conv_U4:
                    literal.ReplaceWith(CilOpCodes.Ldc_I4, unchecked((int)(long)literal.Operand!));
                    break;

                case CilCode.Conv_I8:
                case CilCode.Conv_U8:
                    break;

                default:
                    continue;
            }

            gone.Add(conversion);
            at++;
        }

        return gone;
    }

    private static HashSet<CilInstruction> Negated(IList<CilInstruction> code, HashSet<CilInstruction> named)
    {
        var gone = new HashSet<CilInstruction>(ReferenceEqualityComparer.Instance);
        for (var at = 0; at + 2 < code.Count; at++)
        {
            var nought = code[at];
            var test = code[at + 1];
            var branch = code[at + 2];
            if (nought.OpCode.Code is not CilCode.Ldc_I4 || nought.Operand is not 0) continue;
            if (test.OpCode.Code is not CilCode.Ceq) continue;
            if (branch.OpCode.Code is not (CilCode.Brtrue or CilCode.Brfalse)) continue;
            if (named.Contains(nought) || named.Contains(test) || named.Contains(branch)) continue;

            branch.ReplaceWith(
                branch.OpCode.Code is CilCode.Brtrue ? CilOpCodes.Brfalse : CilOpCodes.Brtrue, branch.Operand);
            gone.Add(nought);
            gone.Add(test);
            at += 2;
        }

        return gone;
    }

    private static HashSet<CilInstruction> Branched(IList<CilInstruction> code, HashSet<CilInstruction> named)
    {
        var gone = new HashSet<CilInstruction>(ReferenceEqualityComparer.Instance);
        for (var at = 1; at + 1 < code.Count; at++)
        {
            var test = code[at];
            var branch = code[at + 1];
            if (named.Contains(branch)) continue;

            var whole = code[at - 1].OpCode.Code is CilCode.Ldc_I4 or CilCode.Ldc_I8 && !named.Contains(test);
            CilOpCode? taken = (test.OpCode.Code, branch.OpCode.Code) switch
            {
                (CilCode.Ceq, CilCode.Brtrue) => CilOpCodes.Beq,
                (CilCode.Ceq, CilCode.Brfalse) => CilOpCodes.Bne_Un,
                (CilCode.Clt, CilCode.Brtrue) => CilOpCodes.Blt,
                (CilCode.Clt_Un, CilCode.Brtrue) => CilOpCodes.Blt_Un,
                (CilCode.Cgt, CilCode.Brtrue) => CilOpCodes.Bgt,
                (CilCode.Cgt_Un, CilCode.Brtrue) => CilOpCodes.Bgt_Un,
                (CilCode.Clt, CilCode.Brfalse) when whole => CilOpCodes.Bge,
                (CilCode.Clt_Un, CilCode.Brfalse) when whole => CilOpCodes.Bge_Un,
                (CilCode.Cgt, CilCode.Brfalse) when whole => CilOpCodes.Ble,
                (CilCode.Cgt_Un, CilCode.Brfalse) when whole => CilOpCodes.Ble_Un,
                _ => null
            };

            if (taken is not { } opCode) continue;

            test.ReplaceWith(opCode, branch.Operand);
            gone.Add(branch);
            at++;
        }

        return gone;
    }

    private static HashSet<CilInstruction> Unlabelled(CilMethodBody body)
    {
        var code = body.Instructions;
        code.CalculateOffsets();

        var moved = new Dictionary<CilInstruction, CilInstruction>(ReferenceEqualityComparer.Instance);
        for (var at = 0; at < code.Count; at++)
        {
            if (code[at].OpCode.Code is not CilCode.Nop) continue;

            var next = at + 1;
            while (next < code.Count && code[next].OpCode.Code is CilCode.Nop) next++;
            if (next >= code.Count || !Together(body, code[at].Offset, code[next].Offset)) continue;

            moved[code[at]] = code[next];
        }

        if (moved.Count == 0) return [];

        foreach (var instruction in code)
        {
            if (instruction.Operand is ICilLabel label)
                instruction.Operand = Moved(label, moved);

            if (instruction.Operand is IList<ICilLabel> labels)
                for (var at = 0; at < labels.Count; at++)
                    labels[at] = Moved(labels[at], moved);
        }

        foreach (var handler in body.ExceptionHandlers)
        {
            handler.TryStart = MovedOrNone(handler.TryStart, moved);
            handler.TryEnd = MovedOrNone(handler.TryEnd, moved);
            handler.HandlerStart = MovedOrNone(handler.HandlerStart, moved);
            handler.HandlerEnd = MovedOrNone(handler.HandlerEnd, moved);
            handler.FilterStart = MovedOrNone(handler.FilterStart, moved);
        }

        return [.. moved.Keys];
    }

    private static bool Together(CilMethodBody body, int first, int second)
    {
        foreach (var handler in body.ExceptionHandlers)
        {
            if (Within(handler.TryStart, handler.TryEnd, first) != Within(handler.TryStart, handler.TryEnd, second))
                return false;

            if (Within(handler.HandlerStart, handler.HandlerEnd, first)
                != Within(handler.HandlerStart, handler.HandlerEnd, second))
                return false;

            if (Within(handler.FilterStart, handler.HandlerStart, first)
                != Within(handler.FilterStart, handler.HandlerStart, second))
                return false;
        }

        return true;
    }

    private static bool Within(ICilLabel? start, ICilLabel? end, int offset)
    {
        return start is not null && offset >= start.Offset && (end is null || offset < end.Offset);
    }

    private static ICilLabel Moved(ICilLabel label, Dictionary<CilInstruction, CilInstruction> moved)
    {
        return label is CilInstructionLabel { Instruction: { } at } && moved.TryGetValue(at, out var next)
            ? new CilInstructionLabel(next)
            : label;
    }

    private static ICilLabel? MovedOrNone(ICilLabel? label, Dictionary<CilInstruction, CilInstruction> moved)
    {
        return label is null ? null : Moved(label, moved);
    }

    private static void Unused(CilMethodBody body)
    {
        var named = new HashSet<CilLocalVariable>(ReferenceEqualityComparer.Instance);
        foreach (var instruction in body.Instructions)
            if (instruction.Operand is CilLocalVariable local)
                named.Add(local);

        var locals = body.LocalVariables;
        for (var at = locals.Count - 1; at >= 0; at--)
            if (!named.Contains(locals[at]))
                locals.RemoveAt(at);
    }

    private static HashSet<CilInstruction> Named(CilMethodBody body)
    {
        var code = body.Instructions;
        code.CalculateOffsets();

        var targets = CilFlow.TargetSet(code);
        var named = new HashSet<CilInstruction>(ReferenceEqualityComparer.Instance);
        foreach (var instruction in code)
            if (targets.Contains(instruction.Offset))
                named.Add(instruction);

        foreach (var handler in body.ExceptionHandlers)
            foreach (var label in new[]
                     {
                         handler.TryStart, handler.TryEnd, handler.HandlerStart, handler.HandlerEnd, handler.FilterStart
                     })
                if (label is CilInstructionLabel { Instruction: { } bound })
                    named.Add(bound);

        return named;
    }

    private static void Removed(CilInstructionCollection code, HashSet<CilInstruction> gone)
    {
        if (gone.Count == 0) return;

        List<CilInstruction> kept = [.. code.Where(instruction => !gone.Contains(instruction))];
        code.Clear();
        foreach (var instruction in kept) code.Add(instruction);
    }
}
