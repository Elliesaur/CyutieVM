using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Rewrites an if and else that each make one call to the same static method over a string literal
///     into one call over a string chosen by the condition.
/// </summary>
internal sealed class ConditionalPrintRewrite : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        var module = context.Module;

        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
            if (method.CilMethodBody is { } body)
                Rewrite(body);
    }

    private static void Rewrite(CilMethodBody body)
    {
        var instructions = body.Instructions;

        for (var index = 0; index < instructions.Count; index++)
            if (instructions[index].IsConditionalBranch()
                && instructions[index].Operand is CilInstructionLabel { Instruction: { } elseHead })
                TryMerge(body, index, elseHead);
    }

    private static void TryMerge(CilMethodBody body, int branch, CilInstruction elseHead)
    {
        var instructions = body.Instructions;
        var elseStart = instructions.IndexOf(elseHead);
        if (elseStart <= branch) return;

        var thenLoad = NextReal(instructions, branch + 1);
        if (thenLoad < 0 || instructions[thenLoad].OpCode.Code != CilCode.Ldstr) return;

        var thenCall = NextReal(instructions, thenLoad + 1);
        if (thenCall < 0) return;

        var jump = NextReal(instructions, thenCall + 1);
        if (jump < 0 || jump >= elseStart) return;
        if (instructions[jump].OpCode.Code is not (CilCode.Br or CilCode.Br_S)) return;
        if (instructions[jump].Operand is not CilInstructionLabel { Instruction: { } end }) return;

        var elseLoad = NextReal(instructions, elseStart);
        if (elseLoad < 0 || instructions[elseLoad].OpCode.Code != CilCode.Ldstr) return;
        if (NextReal(instructions, jump + 1) != elseLoad) return;

        var elseCall = NextReal(instructions, elseLoad + 1);
        if (elseCall < 0 || !IsStringPrint(instructions[thenCall], instructions[elseCall])) return;

        var endIndex = instructions.IndexOf(end);
        if (endIndex < 0) return;
        if (NextReal(instructions, endIndex) != NextReal(instructions, elseCall + 1)) return;

        instructions.CalculateOffsets();
        if (TargetsInside(body, branch, elseCall, elseHead)) return;

        instructions[thenCall].OpCode = CilOpCodes.Nop;
        instructions[thenCall].Operand = null;
        instructions[jump].Operand = new CilInstructionLabel(instructions[elseCall]);
    }

    private static bool IsStringPrint(CilInstruction first, CilInstruction second)
    {
        if (first.OpCode.Code != CilCode.Call || second.OpCode.Code != CilCode.Call) return false;
        if (first.Operand is not IMethodDescriptor left || second.Operand is not IMethodDescriptor right)
            return false;
        if (left.Signature is not { HasThis: false, GenericParameterCount: 0, ParameterTypes: [{ } only] })
            return false;

        return only.IsTypeOf("System", "String")
               && left.Signature.ReturnsValue == false
               && SignatureComparer.Default.Equals(left, right);
    }

    private static bool TargetsInside(CilMethodBody body, int branch, int last, CilInstruction elseHead)
    {
        var instructions = body.Instructions;
        var low = instructions[branch + 1].Offset;
        var high = instructions[last].Offset;

        bool Inside(int offset)
        {
            return offset >= low && offset <= high && offset != elseHead.Offset;
        }

        for (var index = 0; index < instructions.Count; index++)
        {
            if (index >= branch + 1 && index <= last && instructions[index].Operand is CilInstructionLabel)
                continue;

            if (CilFlow.Targets(instructions[index]).Any(Inside)) return true;
        }

        return body.ExceptionHandlers.Any(handler =>
            Inside(handler.TryStart!.Offset) || Inside(handler.TryEnd!.Offset)
            || Inside(handler.HandlerStart!.Offset) || Inside(handler.HandlerEnd!.Offset)
            || (handler.FilterStart is { } filter && Inside(filter.Offset)));
    }

    private static int NextReal(CilInstructionCollection instructions, int from)
    {
        if (from < 0) return -1;

        for (var index = from; index < instructions.Count; index++)
            if (instructions[index].OpCode.Code != CilCode.Nop)
                return index;

        return -1;
    }
}
