using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;

namespace CyutieVM.Core.Compile.ParserTricks.Numbers;

internal abstract class NumberTrick : ParserTrick
{
    public sealed override ParserTrickLayer Layer => ParserTrickLayer.Bodies;

    /// <summary>
    ///     Writes the instructions that follow the load of a number. The load may get another number as long as these
    ///     instructions restore the old one.
    /// </summary>
    public abstract IReadOnlyList<CilInstruction> Write(
        BodyEdit edit, CilInstruction load, CilInstruction next, Random draw);

    protected static bool IsWide(CilInstruction load)
    {
        return load.OpCode.Code is CilCode.Ldc_I8;
    }

    protected static void Take(CilInstruction load, int part)
    {
        if (IsWide(load)) load.Operand = (long)load.Operand! ^ part;
        else load.ReplaceWith(CilOpCodes.Ldc_I4, load.GetLdcI4Constant() ^ part);
    }

    protected static IEnumerable<CilInstruction> Turn(bool isWide, long by)
    {
        yield return isWide
            ? new CilInstruction(CilOpCodes.Ldc_I8, by)
            : new CilInstruction(CilOpCodes.Ldc_I4, unchecked((int)by));
        yield return new CilInstruction(CilOpCodes.Xor);
    }
}
