using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;
using Echo.Ast.Patterns;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Reshapes the stack use of every filter so the lift can follow it.</summary>
internal sealed class FilterStackRewrite : SiteRewrite<CilExceptionHandler>
{
    // The type test that csc writes at the head of a typed filter.
    private static readonly SequencePattern<CilInstruction> TypeTest =
        new CilInstructionPattern(operand => operand is ITypeDefOrRef, CilCode.Isinst)
        + new CilInstructionPattern(null, CilCode.Dup)
        + new CilInstructionPattern(null, CilCode.Brtrue)
        + new CilInstructionPattern(null, CilCode.Pop)
        + new CilInstructionPattern(operand => operand is 0, CilCode.Ldc_I4)
        + new CilInstructionPattern(null, CilCode.Br)
        + Pattern.Any<CilInstruction>();

    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.ExceptionHandlers.Any(handler => handler.HandlerType == CilExceptionHandlerType.Filter);
    }

    protected override IEnumerable<CilExceptionHandler> Sites(RewriteContext context, LiftedBody body)
    {
        return body.Body.ExceptionHandlers.Where(handler => handler is
        {
            HandlerType: CilExceptionHandlerType.Filter,
            FilterStart: CilInstructionLabel { Instruction: not null },
            HandlerStart: CilInstructionLabel { Instruction: not null }
        });
    }

    // The tested value goes through a local. Every value the filter leaves merged on the stack is spilled.
    protected override void Rewrite(RewriteContext context, CilMethodBody body, CilExceptionHandler filter)
    {
        var il = body.Instructions;
        il.ExpandMacros();
        il.CalculateOffsets();

        var from = ((CilInstructionLabel)filter.FilterStart!).Instruction!;
        var to = ((CilInstructionLabel)filter.HandlerStart!).Instruction!;
        if (TypeTestAt(il, from) is { } test)
        {
            var tested = new CilLocalVariable(context.Module.CorLibTypeFactory.Object);
            body.LocalVariables.Add(tested);
            var arm = test[6];
            test[1].Become(CilOpCodes.Stloc, tested);
            il.Insert(il.IndexOf(test[1]) + 1, new CilInstruction(CilOpCodes.Ldloc, tested));
            test[3].Become(CilOpCodes.Nop, null);
            var moved = new CilInstruction(arm.OpCode, arm.Operand);
            arm.Become(CilOpCodes.Ldloc, tested);
            il.Insert(il.IndexOf(arm) + 1, moved);
        }

        StackSpill.Apply(context.Module, body, from, to, true, false);
    }

    private static IList<CilInstruction>? TypeTestAt(CilInstructionCollection il, CilInstruction first)
    {
        var at = il.IndexOf(first);
        if (at < 0 || at + TypeTest.Elements.Count > il.Count) return null;

        var window = new ArraySegment<CilInstruction>([.. il.Skip(at).Take(TypeTest.Elements.Count)]);

        if (!TypeTest.Matches(window) || window[2].Operand is not CilInstructionLabel { Instruction: { } arm }
                                      || !ReferenceEquals(arm, window[6]))
            return null;

        return window;
    }
}
