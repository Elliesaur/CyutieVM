using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Front.Cil.Extensions;

namespace CyutieVM.Core.Compile.ParserTricks.Numbers;

/// <summary>
///     Tests a local that was changed through a reference to it. A tool that follows only direct stores still has the
///     old number.
/// </summary>
internal sealed class ReferenceBranch : BranchTrick
{
    public override string Name => "reference-branch";

    protected override IEnumerable<CilInstruction> WriteTest(BodyEdit edit, CilInstructionLabel to, Random draw)
    {
        var word = edit.Body.Owner!.DeclaringModule!.CorLibTypeFactory.Int32;
        var changed = edit.Body.Declare(new CilLocalVariable(word));
        var reference = edit.Body.Declare(new CilLocalVariable(new ByReferenceTypeSignature(word)));

        return
        [
            new CilInstruction(CilOpCodes.Ldloca, changed),
            new CilInstruction(CilOpCodes.Stloc, reference),
            new CilInstruction(CilOpCodes.Ldc_I4, 0),
            new CilInstruction(CilOpCodes.Stloc, changed),
            new CilInstruction(CilOpCodes.Ldloc, reference),
            new CilInstruction(CilOpCodes.Ldc_I4, draw.Next(1, int.MaxValue)),
            new CilInstruction(CilOpCodes.Stind_I4),
            new CilInstruction(CilOpCodes.Ldloc, changed),
            new CilInstruction(CilOpCodes.Brtrue, to)
        ];
    }
}
