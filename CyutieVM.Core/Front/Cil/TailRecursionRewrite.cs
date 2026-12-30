using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Rewrites a self tail call into a jump to the method's start so that deep recursion runs in one frame.
/// </summary>
internal sealed class TailRecursionRewrite : SiteRewrite<IList<CilInstruction>>
{
    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(instruction => instruction.OpCode.Code is CilCode.Tailcall);
    }

    protected override IEnumerable<IList<CilInstruction>> Sites(RewriteContext context, LiftedBody body)
    {
        var method = body.Body.Owner;
        var recursion = new CilInstructionPattern(null, CilCode.Tailcall)
                        + new CilInstructionPattern(called => ReferenceEquals(called, method), CilCode.Call)
                        + new CilInstructionPattern(null, CilCode.Ret);

        return InstructionWindows.Matching(body.Body.Instructions, recursion);
    }

    // The prefix instruction is reused so that a branch to the call lands on its replacement. Arguments are stored last
    // first because the last is on top of the stack.
    protected override void Rewrite(RewriteContext context, CilMethodBody body, IList<CilInstruction> site)
    {
        if (body.Owner is not { } method) return;

        List<Parameter> stored = [.. method.Parameters.Reverse()];
        if (method.Parameters.ThisParameter is { } receiver) stored.Add(receiver);

        var start = new CilInstructionLabel(body.Instructions[0]);
        var (prefix, call) = (site[0], site[1]);
        if (stored.Count == 0)
        {
            prefix.ReplaceWith(CilOpCodes.Br, start);
            call.ReplaceWith(CilOpCodes.Nop);
            return;
        }

        prefix.ReplaceWith(CilOpCodes.Starg, stored[0]);
        call.ReplaceWith(CilOpCodes.Br, start);
        body.Instructions.InsertRange(body.Instructions.IndexOf(call),
            stored.Skip(1).Select(parameter => new CilInstruction(CilOpCodes.Starg, parameter)));
    }
}
