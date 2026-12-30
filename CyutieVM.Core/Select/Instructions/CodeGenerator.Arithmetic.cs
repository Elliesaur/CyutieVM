using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Select.Instructions.Routines;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select.Instructions;

// Builds the arithmetic the instruction set lacks from ADD, AND, NOT and two shifts without calls.
internal sealed partial class CodeGenerator
{
    private const ulong NarrowingDraw = 0x6E61_7272_6F77_6564UL;

    private void EmitTruncate(byte dst, byte src, int widthBits, bool signed)
    {
        var draw = SeededRandom.Hash(_seed ^ NarrowingDraw, (ulong)_code.Count);
        var routine = (signed ? _signedNarrowings : _narrowings).Pick(draw, _pinnedRoutine, ScratchHeadroom());
        CheckScratchUse(routine, () => routine.Write(dst, src, widthBits));
    }

    private void NarrowMasked(byte dst, byte src, int widthBits)
    {
        MovSafe(dst, Operand.Reg(src));
        _code.Add(Isa.And(Operand.Reg(dst), Operand.Imm(Value.I64((1L << widthBits) - 1))));
    }

    private void NarrowShifted(byte dst, byte src, int widthBits)
    {
        var past = Value.I64(64 - widthBits);
        MovSafe(dst, Operand.Reg(src));
        _code.Add(Isa.ShiftLeft(Operand.Reg(dst), Operand.Imm(past)));
        _code.Add(Isa.ShiftRight(Operand.Reg(dst), Operand.Imm(past)));
    }

    private void NarrowMaskedSubtract(byte dst, byte src, int widthBits)
    {
        NarrowMasked(dst, src, widthBits);
        SignBySubtract(dst, widthBits);
    }

    private void NarrowMaskedExclusive(byte dst, byte src, int widthBits)
    {
        NarrowMasked(dst, src, widthBits);
        SignByExclusive(dst, widthBits);
    }

    private void NarrowShiftedSubtract(byte dst, byte src, int widthBits)
    {
        NarrowShifted(dst, src, widthBits);
        SignBySubtract(dst, widthBits);
    }

    private void NarrowShiftedExclusive(byte dst, byte src, int widthBits)
    {
        NarrowShifted(dst, src, widthBits);
        SignByExclusive(dst, widthBits);
    }

    private static EmissionRoutine<Action<byte, byte, int>> Narrowing(
        string name, int scratch, Action<byte, byte, int> write)
    {
        return new EmissionRoutine<Action<byte, byte, int>> { Name = name, Scratch = scratch, Write = write };
    }

    private void SignBySubtract(byte dst, int widthBits)
    {
        var t = Scratch();
        Overwrite(t, Operand.Reg(dst));
        _code.Add(Isa.And(Operand.Reg(t), Operand.Imm(Value.I64(1L << (widthBits - 1)))));
        _code.Add(Isa.Add(Operand.Reg(t), Operand.Reg(t)));
        SubInPlace(dst, t, t);
    }

    private void SignByExclusive(byte dst, int widthBits)
    {
        var signBit = 1L << (widthBits - 1);
        var sign = Scratch();
        Overwrite(sign, Operand.Imm(Value.I64(signBit)));
        EmitXor(dst, dst, sign);
        _code.Add(Isa.Add(Operand.Reg(dst), Operand.Imm(Value.I64(-signBit))));
    }

    private void EmitMulWide(byte hi, byte lo, byte a, byte b)
    {
        byte i = Scratch(), j = Scratch(), lim = Scratch(), ah = Scratch(), m = Scratch();
        byte pl = Scratch(), ph = Scratch(), c1 = Scratch(), c2 = Scratch();

        Overwrite(lo, Operand.Reg(_layout.Zero));
        Overwrite(hi, Operand.Reg(_layout.Zero));
        Overwrite(i, Operand.Reg(_layout.Zero));
        Overwrite(j, Operand.Imm(Value.I64(63)));
        Overwrite(lim, Operand.Imm(Value.I64(64)));

        Overwrite(ah, Operand.Reg(a));
        _code.Add(Isa.ShiftRight(Operand.Reg(ah), Operand.Imm(Value.I64(1))));

        var loop = _code.Count;
        SubFlags(c2, i, lim, c1);
        var toBody = EmitCondJump(BranchSense.Less);
        var toEnd = EmitUnconditionalJump(Operand.TargetAddr(-1));

        PatchTarget(toBody, _code.Count);

        // All ones when bit i of b is set and zero otherwise.
        Overwrite(m, Operand.Reg(b));
        _code.Add(Isa.ShiftRight(Operand.Reg(m), Operand.Reg(i)));
        _code.Add(Isa.And(Operand.Reg(m), Operand.Imm(Value.I64(1))));
        NegInPlace(m);

        Overwrite(pl, Operand.Reg(a));
        _code.Add(Isa.ShiftLeft(Operand.Reg(pl), Operand.Reg(i)));
        AndInto(pl, m);

        Overwrite(ph, Operand.Reg(ah));
        _code.Add(Isa.ShiftRight(Operand.Reg(ph), Operand.Reg(j)));
        AndInto(ph, m);

        // The carry out of lo + pl.
        Overwrite(c1, Operand.Reg(lo));
        _code.Add(Isa.ShiftRight(Operand.Reg(c1), Operand.Imm(Value.I64(1))));
        Overwrite(c2, Operand.Reg(pl));
        _code.Add(Isa.ShiftRight(Operand.Reg(c2), Operand.Imm(Value.I64(1))));
        _code.Add(Isa.Add(Operand.Reg(c1), Operand.Reg(c2)));
        Overwrite(c2, Operand.Reg(lo));
        AndInto(c2, pl);
        _code.Add(Isa.And(Operand.Reg(c2), Operand.Imm(Value.I64(1))));
        _code.Add(Isa.Add(Operand.Reg(c1), Operand.Reg(c2)));
        _code.Add(Isa.ShiftRight(Operand.Reg(c1), Operand.Imm(Value.I64(63))));

        _code.Add(Isa.Add(Operand.Reg(lo), Operand.Reg(pl)));
        _code.Add(Isa.Add(Operand.Reg(hi), Operand.Reg(ph)));
        _code.Add(Isa.Add(Operand.Reg(hi), Operand.Reg(c1)));

        _code.Add(Isa.Add(Operand.Reg(i), Operand.Imm(Value.I64(1))));
        _code.Add(Isa.Add(Operand.Reg(j), Operand.Imm(Value.I64(-1))));
        EmitUnconditionalJump(Operand.TargetAddr(loop));

        PatchTarget(toEnd, _code.Count);
    }

    private void EmitDivRem(byte dst, byte a, byte b, bool remainder, int widthBits)
    {
        byte t1 = Scratch(), t2 = Scratch(), t3 = Scratch();

        if (!_disableChecks)
        {
            EmitDivZeroGuard(b, t1, t2, t3);
            EmitDivOverflowGuard(a, b, widthBits, t1, t2, t3);
        }

        // Narrower operands are kept sign extended. A division of the whole word differs from a narrow one only for the
        // pair that the overflow guard rejects.
        if (!_disableChecks && Placed(dst, a, b, remainder ? Isa.Remainder : Isa.Divide))
            return;

        byte ua = Scratch(),
            ub = Scratch(),
            rem = Scratch(),
            i = Scratch(),
            q = Scratch(),
            signA = Scratch(),
            signB = Scratch();

        // The destination may be the dividend's register. The signs are copied while the operands are still intact.
        Overwrite(signA, Operand.Reg(a));
        Overwrite(signB, Operand.Reg(b));

        EmitAbs(ua, a, t1, t2);
        EmitAbs(ub, b, t1, t2);

        Overwrite(q, Operand.Reg(_layout.Zero));
        Overwrite(rem, Operand.Reg(_layout.Zero));
        Overwrite(i, Operand.Imm(Value.I64(63)));

        var loop = _code.Count;
        SubFlags(t2, i, _layout.Zero, t1);
        var toDone = EmitCondJump(BranchSense.Less);

        // rem = (rem << 1) | bit i of ua.
        _code.Add(Isa.ShiftLeft(Operand.Reg(rem), Operand.Imm(Value.I64(1))));
        Overwrite(t1, Operand.Reg(ua));
        _code.Add(Isa.ShiftRight(Operand.Reg(t1), Operand.Reg(i)));
        _code.Add(Isa.And(Operand.Reg(t1), Operand.Imm(Value.I64(1))));
        _code.Add(Isa.Add(Operand.Reg(rem), Operand.Reg(t1)));

        // An unsigned test of rem against ub. An absolute value is below 2^63 but rem may have its top bit set.
        Overwrite(t1, Operand.Reg(rem));
        _code.Add(Isa.ShiftRight(Operand.Reg(t1),
            Operand.Imm(Value.I64(63))));
        SubFlags(t2, t1, _layout.Zero, t3);
        var toSigned = EmitCondJump(BranchSense.LessOrEqual);
        var toGeFromHi = EmitUnconditionalJump(Operand.TargetAddr(-1));

        PatchTarget(toSigned, _code.Count);
        SubFlags(t2, rem, ub, t1);
        var toSkip = EmitCondJump(BranchSense.Less);

        PatchTarget(toGeFromHi, _code.Count);
        SubInPlace(rem, ub, t1);
        Overwrite(t1, Operand.Imm(Value.I64(1)));
        _code.Add(Isa.ShiftLeft(Operand.Reg(t1), Operand.Reg(i)));
        _code.Add(Isa.Add(Operand.Reg(q), Operand.Reg(t1)));

        PatchTarget(toSkip, _code.Count);
        _code.Add(Isa.Add(Operand.Reg(i), Operand.Imm(Value.I64(-1))));
        EmitUnconditionalJump(Operand.TargetAddr(loop));

        PatchTarget(toDone, _code.Count);

        if (remainder)
        {
            Overwrite(dst, Operand.Reg(rem));
            EmitNegateIf(BranchSense.Less, signA, t1, t2, dst);
        }
        else
        {
            Overwrite(dst, Operand.Reg(q));
            EmitNegateIfSignsDiffer(signA, signB, t1, t2, dst);
        }
    }

    private void EmitDivRemUnsigned(byte dst, byte a, byte b, bool remainder)
    {
        byte t1 = Scratch(), t2 = Scratch(), t3 = Scratch();

        if (!_disableChecks)
            EmitDivZeroGuard(b, t1, t2, t3);

        // The set's own division has no result for a zero divisor. It is used only behind the guard.
        if (!_disableChecks
            && Placed(dst, a, b, remainder ? Isa.RemainderUnsigned : Isa.DivideUnsigned))
            return;

        byte rem = Scratch(),
            i = Scratch(),
            q = Scratch(),
            carry = Scratch();

        Overwrite(q, Operand.Reg(_layout.Zero));
        Overwrite(rem, Operand.Reg(_layout.Zero));
        Overwrite(i, Operand.Imm(Value.I64(63)));

        var loop = _code.Count;
        SubFlags(t2, i, _layout.Zero, t1);
        var toDone = EmitCondJump(BranchSense.Less);

        // carry = the bit the doubling below shifts out of the cell.
        Overwrite(carry, Operand.Reg(rem));
        _code.Add(Isa.ShiftRight(Operand.Reg(carry), Operand.Imm(Value.I64(63))));

        // rem = (rem << 1) | bit i of a.
        _code.Add(Isa.ShiftLeft(Operand.Reg(rem), Operand.Imm(Value.I64(1))));
        Overwrite(t1, Operand.Reg(a));
        _code.Add(Isa.ShiftRight(Operand.Reg(t1), Operand.Reg(i)));
        _code.Add(Isa.And(Operand.Reg(t1), Operand.Imm(Value.I64(1))));
        _code.Add(Isa.Add(Operand.Reg(rem), Operand.Reg(t1)));

        SubFlags(t2, carry, _layout.Zero, t1);
        var toCompare = EmitCondJump(BranchSense.LessOrEqual);
        var toGeFromCarry = EmitUnconditionalJump(Operand.TargetAddr(-1));

        PatchTarget(toCompare, _code.Count);
        EmitUnsignedBorrow(t3, rem, b, t1, t2);
        SubFlags(t2, t3, _layout.Zero, t1);
        var toGeFromCompare = EmitCondJump(BranchSense.LessOrEqual);
        var toSkip = EmitUnconditionalJump(Operand.TargetAddr(-1));

        PatchTarget(toGeFromCarry, _code.Count);
        PatchTarget(toGeFromCompare, _code.Count);
        SubInPlace(rem, b, t1);
        Overwrite(t1, Operand.Imm(Value.I64(1)));
        _code.Add(Isa.ShiftLeft(Operand.Reg(t1), Operand.Reg(i)));
        _code.Add(Isa.Add(Operand.Reg(q), Operand.Reg(t1)));

        PatchTarget(toSkip, _code.Count);
        _code.Add(Isa.Add(Operand.Reg(i), Operand.Imm(Value.I64(-1))));
        EmitUnconditionalJump(Operand.TargetAddr(loop));

        PatchTarget(toDone, _code.Count);
        Overwrite(dst, Operand.Reg(remainder ? rem : q));
    }

    private void EmitUnsignedBorrow(byte dst, byte left, byte right, byte t1, byte t2)
    {
        // t1 is left minus right.
        EmitNegate(t1, right);
        _code.Add(Isa.Add(Operand.Reg(t1), Operand.Reg(left)));

        // t2 = ~left | right = ~(left & ~right).
        EmitComplement(t2, right);
        AndInto(t2, left);
        _code.Add(Isa.Not(Operand.Reg(t2)));

        // t1 = (~left | right) & (left minus right).
        AndInto(t1, t2);

        // dst = ~left & right.
        EmitComplement(dst, left);
        AndInto(dst, right);

        // ORs t1 into dst and keeps only the borrow bit.
        _code.Add(Isa.Not(Operand.Reg(dst)));
        _code.Add(Isa.Not(Operand.Reg(t1)));
        AndInto(dst, t1);
        _code.Add(Isa.Not(Operand.Reg(dst)));
        _code.Add(Isa.ShiftRight(Operand.Reg(dst), Operand.Imm(Value.I64(63))));
    }

    private void EmitAbs(byte dst, byte src, byte t1, byte t2)
    {
        Overwrite(dst, Operand.Reg(src));
        EmitNegateIf(BranchSense.Less, src, t1, t2, dst);
    }

    private void EmitNegateIf(BranchSense guard, byte cond, byte t1, byte t2, byte dst)
    {
        SubFlags(t2, cond, _layout.Zero, t1);
        var toNeg = EmitCondJump(guard);
        var toEnd = EmitUnconditionalJump(Operand.TargetAddr(-1));
        PatchTarget(toNeg, _code.Count);
        NegInPlace(dst);
        PatchTarget(toEnd, _code.Count);
    }

    private void EmitNegateIfSignsDiffer(byte a, byte b, byte t1, byte t2, byte dst)
    {
        SubFlags(t2, a, _layout.Zero, t1);
        var aNeg = EmitCondJump(BranchSense.Less);
        SubFlags(t2, b, _layout.Zero, t1);
        var differ = EmitCondJump(BranchSense.Less);
        var same1 = EmitUnconditionalJump(Operand.TargetAddr(-1));

        PatchTarget(aNeg, _code.Count);
        SubFlags(t2, b, _layout.Zero, t1);
        var same2 = EmitCondJump(BranchSense.Less);
        // a < 0 and b >= 0 falls through to differ.

        PatchTarget(differ, _code.Count);
        NegInPlace(dst);
        var end = _code.Count;
        PatchTarget(same1, end);
        PatchTarget(same2, end);
    }
}
