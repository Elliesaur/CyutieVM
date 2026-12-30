using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;

namespace CyutieVM.Core.Compile.ParserTricks.Numbers;

/// <summary>
///     Adds one to a <see cref="float" /> too large to hold the sum. A tool that computes in <see cref="double" /> gets
///     another number.
/// </summary>
internal sealed class SingleBranch : BranchTrick
{
    private const int LeastPower = 26;

    private const int MostPower = 50;

    public override string Name => "single-branch";

    protected override IEnumerable<CilInstruction> WriteTest(BodyEdit edit, CilInstructionLabel to, Random draw)
    {
        // At this size neighbouring values are at least eight apart and the number added is less than half of that.
        var large = MathF.ScaleB(draw.Next(0x800000, 0x1000000), draw.Next(LeastPower, MostPower) - 23);

        return
        [
            new CilInstruction(CilOpCodes.Ldc_R4, large),
            new CilInstruction(CilOpCodes.Ldc_R4, (float)draw.Next(1, 4)),
            new CilInstruction(CilOpCodes.Add),
            new CilInstruction(CilOpCodes.Ldc_R4, large),
            new CilInstruction(CilOpCodes.Beq, to)
        ];
    }
}
