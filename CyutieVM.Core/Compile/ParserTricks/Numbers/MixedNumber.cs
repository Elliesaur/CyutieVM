using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Front.Cil.Extensions;

namespace CyutieVM.Core.Compile.ParserTricks.Numbers;

/// <summary>
///     Computes part of a number from signed and unsigned locals. A decompiler that infers the type of each side again
///     for every operator takes three times as long with each one.
/// </summary>
internal sealed class MixedNumber : NumberTrick
{
    private const int Operators = 22;

    public override string Name => "mixed-number";

    public override IReadOnlyList<CilInstruction> Write(
        BodyEdit edit, CilInstruction load, CilInstruction next, Random draw)
    {
        var words = edit.Body.Owner!.DeclaringModule!.CorLibTypeFactory;
        var start = edit.Body.Declare(new CilLocalVariable(words.UInt32));
        CilLocalVariable[] others =
            [
                edit.Body.Declare(new CilLocalVariable(words.Int32)),
                edit.Body.Declare(new CilLocalVariable(words.Int32))
            ];
        var value = draw.Next(1 << 16, int.MaxValue);
        int[] held = [draw.Next(1 << 16, int.MaxValue), draw.Next(1 << 16, int.MaxValue)];

        List<CilInstruction> written =
        [
            new CilInstruction(CilOpCodes.Ldc_I4, value),
            new CilInstruction(CilOpCodes.Stloc, start),
            new CilInstruction(CilOpCodes.Ldc_I4, held[0]),
            new CilInstruction(CilOpCodes.Stloc, others[0]),
            new CilInstruction(CilOpCodes.Ldc_I4, held[1]),
            new CilInstruction(CilOpCodes.Stloc, others[1]),
            new CilInstruction(CilOpCodes.Ldloc, start)
        ];
        for (var at = 0; at < Operators; at++)
        {
            var other = draw.Next(others.Length);
            var adds = draw.Next(2) == 0;
            value = adds ? unchecked(value + held[other]) : value ^ held[other];
            written.Add(new CilInstruction(CilOpCodes.Ldloc, others[other]));
            written.Add(new CilInstruction(adds ? CilOpCodes.Add : CilOpCodes.Xor));
        }

        Take(load, value);
        if (IsWide(load)) written.Add(new CilInstruction(CilOpCodes.Conv_I8));
        written.Add(new CilInstruction(CilOpCodes.Xor));

        return written;
    }
}
