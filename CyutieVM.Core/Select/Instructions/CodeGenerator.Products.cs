using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select.Instructions;

// Multiplication without a multiply opcode. The build seed and site choose one of several routines so that no single
// loop shape identifies a product. Each returns the low 64 bits.
internal sealed partial class CodeGenerator
{
    private void EmitMul(byte dst, byte a, byte b)
    {
        if (Joined(dst, a, b, Isa.Multiply)) return;

        var draw = SeededRandom.Hash(_seed, (ulong)_code.Count);
        var (multiplicand, multiplier) = (draw & 0x100) == 0 ? (a, b) : (b, a);

        var routine = _products.Pick(draw, _pinnedRoutine, ScratchHeadroom());
        CheckScratchUse(routine, () => routine.Write(dst, multiplicand, multiplier));
    }

    private void MulAscending(byte dst, byte a, byte b)
    {
        byte acc = Scratch(), i = Scratch(), lim = Scratch(), t1 = Scratch(), t2 = Scratch();

        Overwrite(acc, Operand.Reg(_layout.Zero));
        Overwrite(i, Operand.Reg(_layout.Zero));
        Overwrite(lim, Operand.Imm(Value.I64(64)));

        var loop = _code.Count;
        SubFlags(t2, i, lim, t1);
        var toBody = EmitCondJump(BranchSense.Less);
        var toEnd = EmitUnconditionalJump(Operand.TargetAddr(-1));

        PatchTarget(toBody, _code.Count);
        Partial(acc, a, b, i, t1, t2);
        _code.Add(Isa.Add(Operand.Reg(i), Operand.Imm(Value.I64(1))));
        EmitUnconditionalJump(Operand.TargetAddr(loop));

        PatchTarget(toEnd, _code.Count);
        Overwrite(dst, Operand.Reg(acc));
    }

    private void MulDescending(byte dst, byte a, byte b)
    {
        byte acc = Scratch(), i = Scratch(), t1 = Scratch(), t2 = Scratch();

        Overwrite(acc, Operand.Reg(_layout.Zero));
        Overwrite(i, Operand.Imm(Value.I64(63)));

        var loop = _code.Count;
        Partial(acc, a, b, i, t1, t2);

        _code.Add(Isa.Add(Operand.Reg(i), Operand.Imm(Value.I64(-1))));
        MarkFlagSetter();
        var toEnd = EmitCondJump(BranchSense.Less);
        EmitUnconditionalJump(Operand.TargetAddr(loop));

        PatchTarget(toEnd, _code.Count);
        Overwrite(dst, Operand.Reg(acc));
    }

    private void MulRunning(byte dst, byte a, byte b)
    {
        byte acc = Scratch(), m = Scratch(), n = Scratch(), t1 = Scratch(), t2 = Scratch();

        Overwrite(acc, Operand.Reg(_layout.Zero));
        Overwrite(m, Operand.Reg(a));
        Overwrite(n, Operand.Reg(b));

        var loop = _code.Count;
        var (toBody, toEnd) = Remaining(n, t1, t2);

        PatchTarget(toBody, _code.Count);

        // Turns the low bit into a mask. The addend is then the multiplicand or zero.
        Overwrite(t1, Operand.Reg(n));
        _code.Add(Isa.And(Operand.Reg(t1), Operand.Imm(Value.I64(1))));
        NegInPlace(t1);
        Overwrite(t2, Operand.Reg(m));
        AndInto(t2, t1);
        _code.Add(Isa.Add(Operand.Reg(acc), Operand.Reg(t2)));
        Walk(m, n);
        EmitUnconditionalJump(Operand.TargetAddr(loop));

        PatchTarget(toEnd, _code.Count);
        Overwrite(dst, Operand.Reg(acc));
    }

    private void MulRunningBranched(byte dst, byte a, byte b)
    {
        byte acc = Scratch(), m = Scratch(), n = Scratch(), t1 = Scratch(), t2 = Scratch();

        Overwrite(acc, Operand.Reg(_layout.Zero));
        Overwrite(m, Operand.Reg(a));
        Overwrite(n, Operand.Reg(b));

        var loop = _code.Count;
        var (toBody, toEnd) = Remaining(n, t1, t2);

        PatchTarget(toBody, _code.Count);
        Overwrite(t1, Operand.Reg(n));
        _code.Add(Isa.And(Operand.Reg(t1), Operand.Imm(Value.I64(1))));
        _code.Add(Isa.Add(Operand.Reg(t1), Operand.Imm(Value.I64(0))));
        MarkFlagSetter();

        // The bit is 0 or 1 and not greater than zero therefore means it is clear.
        var past = EmitCondJump(BranchSense.LessOrEqual);
        _code.Add(Isa.Add(Operand.Reg(acc), Operand.Reg(m)));

        PatchTarget(past, _code.Count);
        Walk(m, n);
        EmitUnconditionalJump(Operand.TargetAddr(loop));

        PatchTarget(toEnd, _code.Count);
        Overwrite(dst, Operand.Reg(acc));
    }

    private void Partial(byte acc, byte a, byte b, byte i, byte t1, byte t2)
    {
        Overwrite(t1, Operand.Reg(b));
        _code.Add(Isa.ShiftRight(Operand.Reg(t1), Operand.Reg(i)));
        _code.Add(Isa.And(Operand.Reg(t1), Operand.Imm(Value.I64(1))));
        Neg(t2, t1);
        Overwrite(t1, Operand.Reg(a));
        _code.Add(Isa.ShiftLeft(Operand.Reg(t1), Operand.Reg(i)));
        AndInto(t1, t2);
        _code.Add(Isa.Add(Operand.Reg(acc), Operand.Reg(t1)));
    }

    private (int ToBody, int ToEnd) Remaining(byte n, byte t1, byte spare)
    {
        if ((SeededRandom.Hash(_seed, (ulong)_code.Count) & 1) == 0)
        {
            SubFlags(t1, n, _layout.Zero, spare);
        }
        else
        {
            Overwrite(t1, Operand.Reg(n));
            _code.Add(Isa.Add(Operand.Reg(t1), Operand.Imm(Value.I64(0))));
            MarkFlagSetter();
        }

        return (EmitCondJump(BranchSense.Less), EmitCondJump(BranchSense.LessOrEqual));
    }

    private void Walk(byte m, byte n)
    {
        var up = Isa.ShiftLeft(Operand.Reg(m), Operand.Imm(Value.I64(1)));
        var down = Isa.ShiftRight(Operand.Reg(n), Operand.Imm(Value.I64(1)));

        if ((SeededRandom.Hash(_seed, (ulong)_code.Count) & 1) == 0)
        {
            _code.Add(up);
            _code.Add(down);

            return;
        }

        _code.Add(down);
        _code.Add(up);
    }
}
