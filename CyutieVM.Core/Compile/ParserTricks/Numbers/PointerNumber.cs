using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Front.Cil.Extensions;

namespace CyutieVM.Core.Compile.ParserTricks.Numbers;

/// <summary>
///     Computes part of a number by repeatedly reading through a pointer that the last read gave. A decompiler that
///     translates each address twice takes twice as long with every read.
/// </summary>
internal sealed class PointerNumber : NumberTrick
{
    private const int Reads = 26;

    public override string Name => "pointer-number";

    public override IReadOnlyList<CilInstruction> Write(
        BodyEdit edit, CilInstruction load, CilInstruction next, Random draw)
    {
        // The cell contains its own address.
        var word = edit.Body.Owner!.DeclaringModule!.CorLibTypeFactory.Int32;
        var cell = edit.Body.Declare(new CilLocalVariable(word));
        var pointer = edit.Body.Declare(new CilLocalVariable(new PointerTypeSignature(word)));
        var value = draw.Next(1 << 16, int.MaxValue);

        List<CilInstruction> written =
        [
            new CilInstruction(CilOpCodes.Ldc_I4, 0),
            new CilInstruction(CilOpCodes.Stloc, cell),
            new CilInstruction(CilOpCodes.Ldloca, cell),
            new CilInstruction(CilOpCodes.Conv_U),
            new CilInstruction(CilOpCodes.Stloc, pointer),
            .. Enumerable.Range(0, Reads).Select(_ => new CilInstruction(CilOpCodes.Ldloc, pointer)),
            new CilInstruction(CilOpCodes.Ldloc, cell)
        ];
        for (var at = 0; at < Reads; at++)
            written.AddRange(
            [
                new CilInstruction(CilOpCodes.Conv_I),
                new CilInstruction(CilOpCodes.Ldc_I4, sizeof(int)),
                new CilInstruction(CilOpCodes.Mul),
                new CilInstruction(CilOpCodes.Add),
                new CilInstruction(CilOpCodes.Ldind_I4)
            ]);

        Take(load, value);
        written.Add(new CilInstruction(CilOpCodes.Ldc_I4, value));
        written.Add(new CilInstruction(CilOpCodes.Xor));
        if (IsWide(load)) written.Add(new CilInstruction(CilOpCodes.Conv_I8));
        written.Add(new CilInstruction(CilOpCodes.Xor));

        return written;
    }
}
