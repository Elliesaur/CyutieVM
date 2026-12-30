using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select.Instructions;

// Bitwise operations built from AND and NOT unless the chosen set has the operation.
internal sealed partial class CodeGenerator
{
    private void EmitOr(byte dst, byte a, byte b)
    {
        if (Joined(dst, a, b, Isa.Or)) return;

        var t = Scratch();
        EmitComplement(t, b);
        EmitComplement(dst, a);
        AndInto(dst, t);
        _code.Add(Isa.Not(Operand.Reg(dst)));
    }

    private void EmitXor(byte dst, byte a, byte b)
    {
        if (Joined(dst, a, b, Isa.Xor)) return;

        var t = Scratch();
        Overwrite(t, Operand.Reg(a));
        AndInto(t, b);
        _code.Add(Isa.Not(Operand.Reg(t)));
        EmitOr(dst, a, b);
        AndInto(dst, t);
    }

    private bool Joined(byte dst, byte a, byte b, Func<SetEncoder?, Operand, Operand, Instruction?> write)
    {
        if (dst == b) (a, b) = (b, a);
        if (write(_spelling, Operand.Reg(dst), Operand.Reg(b)) is not { } written) return false;

        Overwrite(dst, Operand.Reg(a));
        _code.Add(written);

        return true;
    }

    private bool Placed(
        byte dst, byte a, byte b, Func<SetEncoder?, Operand, Operand, Instruction?> write)
    {
        if (write(_spelling, Operand.Reg(dst), Operand.Reg(b)) is null) return false;

        var source = b;
        if (dst == b)
        {
            source = Scratch();
            Overwrite(source, Operand.Reg(b));
        }

        Overwrite(dst, Operand.Reg(a));
        if (write(_spelling, Operand.Reg(dst), Operand.Reg(source)) is { } written) _code.Add(written);

        return true;
    }

    private void EmitMaskSelect(byte dst, byte cond, byte whenTrue, byte whenFalse)
    {
        var mask = Scratch();
        Neg(mask, cond);

        var taken = Scratch();
        Overwrite(taken, Operand.Reg(whenTrue));
        AndInto(taken, mask);

        _code.Add(Isa.Not(Operand.Reg(mask)));

        var untaken = Scratch();
        Overwrite(untaken, Operand.Reg(whenFalse));
        AndInto(untaken, mask);

        EmitOr(dst, taken, untaken);
    }
}
