using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Stores a value of one of the module's value types in a local before it is boxed.</summary>
internal sealed class BoxOperandRewrite : SiteRewrite<CilInstruction>
{
    private static readonly CilInstructionPattern OwnValueBox = new(
        operand => operand is TypeDefinition { IsValueType: true }, CilCode.Box);

    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(OwnValueBox.Matches);
    }

    // Matches a box of an own value that does not come straight from a local or parameter.
    protected override IEnumerable<CilInstruction> Sites(RewriteContext context, LiftedBody body)
    {
        var code = body.Body.Instructions;
        var targets = StackedBoxRewrite.TargetsOf(body.Body);

        return code.Where((box, at) => OwnValueBox.Matches(box) && !ReadsSlot(code, targets, at));
    }

    // The box instruction is reused for the store to keep branches to it valid.
    protected override void Rewrite(RewriteContext context, CilMethodBody body, CilInstruction box)
    {
        var type = (TypeDefinition)box.Operand!;
        var held = body.Declare(new CilLocalVariable(type.ToTypeSignature(true)));
        box.Become(CilOpCodes.Stloc, held);
        body.Instructions.InsertRange(body.Instructions.IndexOf(box) + 1,
            [new CilInstruction(CilOpCodes.Ldloc, held), new CilInstruction(CilOpCodes.Box, type)]);
    }

    private static bool ReadsSlot(CilInstructionCollection code, HashSet<CilInstruction> targets, int at)
    {
        if (at == 0) return false;

        var read = code[at - 1];

        return (read.IsLdloc() || read.IsLdarg()) && !targets.Contains(code[at]);
    }

    internal static bool IsOwnValueBox(CilInstruction instruction)
    {
        return OwnValueBox.Matches(instruction);
    }
}
