using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Front.Cil.Extensions;

namespace CyutieVM.Core.Compile.ParserTricks.Numbers;

/// <summary>
///     Passes part of a number through a Boolean local. The runtime keeps its low byte. A tool that reads such a local
///     as zero or one or removes a store followed by a load gets another number.
/// </summary>
internal sealed class BooleanNumber : NumberTrick
{
    public override string Name => "boolean-number";

    public override IReadOnlyList<CilInstruction> Write(
        BodyEdit edit, CilInstruction load, CilInstruction next, Random draw)
    {
        var part = draw.Next(2, 0x100);
        var above = draw.Next(1, 0x7FFFFF) << 8;
        Take(load, part);

        var truth = edit.Body.Declare(
            new CilLocalVariable(edit.Body.Owner!.DeclaringModule!.CorLibTypeFactory.Boolean));
        List<CilInstruction> written =
        [
            new CilInstruction(CilOpCodes.Ldc_I4, above | part),
            new CilInstruction(CilOpCodes.Stloc, truth),
            new CilInstruction(CilOpCodes.Ldloc, truth)
        ];
        if (IsWide(load)) written.Add(new CilInstruction(CilOpCodes.Conv_U8));
        written.Add(new CilInstruction(CilOpCodes.Xor));

        return written;
    }
}
