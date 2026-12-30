using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;

namespace CyutieVM.Core.Compile.ParserTricks.Numbers;

/// <summary>
///     A trick that changes a loaded number behind a branch the runtime always takes. A tool that evaluates the test
///     wrongly removes the branch and keeps the change.
/// </summary>
internal abstract class BranchTrick : NumberTrick
{
    public sealed override IReadOnlyList<CilInstruction> Write(
        BodyEdit edit, CilInstruction load, CilInstruction next, Random draw)
    {
        return
        [
            .. WriteTest(edit, new CilInstructionLabel(next), draw),
            .. Turn(IsWide(load), draw.NextInt64())
        ];
    }

    /// <summary>Writes a test and a branch to a label that the runtime always takes.</summary>
    protected abstract IEnumerable<CilInstruction> WriteTest(BodyEdit edit, CilInstructionLabel to, Random draw);
}
