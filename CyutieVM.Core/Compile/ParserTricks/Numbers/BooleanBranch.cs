using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Front.Cil.Extensions;

namespace CyutieVM.Core.Compile.ParserTricks.Numbers;

/// <summary>
///     Tests a truth value whose low byte is zero. A tool that stores every nonzero number as true gets the other
///     answer.
/// </summary>
internal sealed class BooleanBranch : BranchTrick
{
    public override string Name => "boolean-branch";

    protected override IEnumerable<CilInstruction> WriteTest(BodyEdit edit, CilInstructionLabel to, Random draw)
    {
        var truth = edit.Body.Declare(
            new CilLocalVariable(edit.Body.Owner!.DeclaringModule!.CorLibTypeFactory.Boolean));

        return
        [
            new CilInstruction(CilOpCodes.Ldc_I4, draw.Next(1, 0x7FFFFF) << 8),
            new CilInstruction(CilOpCodes.Stloc, truth),
            new CilInstruction(CilOpCodes.Ldloc, truth),
            new CilInstruction(CilOpCodes.Brfalse, to)
        ];
    }
}
