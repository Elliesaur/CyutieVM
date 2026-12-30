using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Adds an instruction in front of any body whose first instruction is a branch target.</summary>
internal sealed class EntryHeadRewrite : SiteRewrite<CilInstruction>
{
    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Count > 0 && Entered(body.Instructions);
    }

    protected override IEnumerable<CilInstruction> Sites(RewriteContext context, LiftedBody body)
    {
        return [body.Body.Instructions[0]];
    }

    protected override void Rewrite(RewriteContext context, CilMethodBody body, CilInstruction first)
    {
        body.Instructions.Insert(0, new CilInstruction(CilOpCodes.Nop));
    }

    protected override void Finish(CilMethodBody body)
    {
        body.SizeBranches();
    }

    private static bool Entered(CilInstructionCollection il)
    {
        var first = il[0];
        foreach (var instruction in il)
            if (instruction.Labels().Any(one => Names(one, first)))
                return true;

        return false;
    }

    private static bool Names(ICilLabel label, CilInstruction first)
    {
        return label is CilInstructionLabel { Instruction: { } named } && ReferenceEquals(named, first);
    }
}
