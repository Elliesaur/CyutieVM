using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Lets every path into a try meet on an instruction in front of it. A value the paths agree on would otherwise be
///     computed inside the try and a fault could come before it.
/// </summary>
internal sealed class TryHeadRewrite : SiteRewrite<CilInstruction>
{
    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.ExceptionHandlers.Count > 0;
    }

    protected override IEnumerable<CilInstruction> Sites(RewriteContext context, LiftedBody body)
    {
        var code = body.Body.Instructions;
        var handlers = body.Body.ExceptionHandlers;

        return handlers
            .Select(handler => CilFlow.IndexOf(code, handler.TryStart!))
            .Distinct()
            .Where(start => !handlers.Any(handler => IsAt(code, handler.HandlerStart, start)
                                                     || IsAt(code, handler.FilterStart, start)))
            .Where(start => CountEntries(body.Body, start) > 1)
            .Select(start => code[start])
            .ToList();
    }

    protected override void Rewrite(RewriteContext context, CilMethodBody body, CilInstruction first)
    {
        var code = body.Instructions;
        var start = code.IndexOf(first);
        var entering = EnteringFrom(body, start).ToList();
        var head = new CilInstruction(CilOpCodes.Nop);
        foreach (var branch in entering) Retarget(code, branch, start, head);

        // A region that ends where the try starts ends in front of the new instruction.
        foreach (var handler in body.ExceptionHandlers)
        {
            if (IsAt(code, handler.TryEnd, start)) handler.TryEnd = head.CreateLabel();
            if (IsAt(code, handler.HandlerEnd, start)) handler.HandlerEnd = head.CreateLabel();
        }

        code.Insert(start, head);
    }

    protected override void Finish(CilMethodBody body)
    {
        body.SizeBranches();
    }

    private static int CountEntries(CilMethodBody body, int start)
    {
        var falls = start > 0 && CilFlow.FallsThrough(body.Instructions[start - 1]) ? 1 : 0;

        return falls + EnteringFrom(body, start).Count();
    }

    // A branch from inside the try back to its start stays in the try.
    private static IEnumerable<CilInstruction> EnteringFrom(CilMethodBody body, int start)
    {
        var code = body.Instructions;
        var end = body.ExceptionHandlers
            .Where(handler => IsAt(code, handler.TryStart, start))
            .Max(handler => CilFlow.IndexOf(code, handler.TryEnd!));

        return code.Where(
            (instruction, at) => (at < start || at >= end)
                                 && instruction.Labels().Any(label => CilFlow.IndexOf(code, label) == start));
    }

    private static void Retarget(CilInstructionCollection code, CilInstruction branch, int start, CilInstruction head)
    {
        ICilLabel[] labels =
        [
            .. branch.Labels().Select(label => CilFlow.IndexOf(code, label) == start ? head.CreateLabel() : label)
        ];
        branch.Operand = branch.OpCode.Code == CilCode.Switch ? labels.ToList() : labels[0];
    }

    private static bool IsAt(CilInstructionCollection code, ICilLabel? label, int at)
    {
        return label is not null && CilFlow.IndexOf(code, label) == at;
    }
}
