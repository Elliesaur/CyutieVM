using CyutieVM.Core.Compile.ExceptionHandling;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;
using ENode = CyutieVM.Core.EGraph.ENode;

namespace CyutieVM.Core.Select.Instructions;

// Inline guards for casts, array indexes, dereferences, divisors and checked arithmetic.
internal sealed partial class CodeGenerator
{
    private void EmitCastCheck(ENode node)
    {
        var refReg = RegOf(node.Children[0]);
        var expectedKey = node.Constant.AsI64();
        var keyOffset = node.Aux;

        // Null casts to anything. A handle is never negative and the test for not above zero therefore finds null.
        EmitSub(Scratch(), refReg, _layout.Zero);
        var jNullIndex = EmitCondJump(BranchSense.LessOrEqual);

        var keyReg = Scratch();
        Add(keyReg, Operand.Mem(refReg, keyOffset));
        var expReg = Scratch();
        Add(expReg, Operand.Imm(Value.I64(expectedKey)));
        EmitSub(Scratch(), keyReg, expReg);

        var jltIndex = EmitCondJump(BranchSense.Less);
        var jleIndex = EmitCondJump(BranchSense.LessOrEqual);

        var trapAddr = _code.Count;
        EmitRaise(ExceptionMask.InvalidCast(_seed), Scratch(), faultKind: (int)SynthesizedFault.InvalidCast);

        var passAddr = _code.Count;
        MovSafe(Reg(node), Operand.Reg(refReg));

        PatchTarget(jNullIndex, passAddr);
        PatchTarget(jltIndex, trapAddr);
        PatchTarget(jleIndex, passAddr);
    }

    private void EmitBoundsCheck(ENode node)
    {
        var idxReg = RegOf(node.Children[0]);
        var lenReg = RegOf(node.Children[1]);

        EmitSub(Scratch(), idxReg, _layout.Zero);
        var jltNegativeIndex = EmitCondJump(BranchSense.Less);

        EmitSub(Scratch(), idxReg, lenReg);
        var jltInRange = EmitCondJump(BranchSense.Less);

        var trapAddr = _code.Count;
        // One range guard covers array indexes and allocation lengths. .NET raises different exceptions for them and
        // the node says which.
        var fault = (SynthesizedFault)node.Aux;
        var mask = fault == SynthesizedFault.Overflow
            ? ExceptionMask.Overflow(_seed)
            : ExceptionMask.IndexOutOfRange(_seed);
        EmitRaise(mask, Scratch(), faultKind: (int)fault);

        var passAddr = _code.Count;
        MovSafe(Reg(node), Operand.Reg(idxReg));

        PatchTarget(jltNegativeIndex, trapAddr);
        PatchTarget(jltInRange, passAddr);
    }

    private void EmitNullCheck(ENode node)
    {
        var refReg = RegOf(node.Children[0]);

        EmitSub(Scratch(), refReg, _layout.Zero);
        var toNegative = EmitCondJump(BranchSense.Less);
        var toRaise = EmitCondJump(BranchSense.LessOrEqual);
        var toPass = EmitUnconditionalJump(Operand.TargetAddr(-1));

        PatchTarget(toRaise, _code.Count);
        EmitRaise(ExceptionMask.NullReference(_seed), Scratch(), faultKind: (int)SynthesizedFault.NullReference);

        var passAddr = _code.Count;
        PatchTarget(toNegative, passAddr);
        PatchTarget(toPass, passAddr);
        MovSafe(Reg(node), Operand.Reg(refReg));
    }

    private void EmitDivZeroGuard(byte b, byte t1, byte t2, byte t3)
    {
        SubFlags(t2, b, _layout.Zero, t1);
        var toOk1 = EmitCondJump(BranchSense.Less);
        var toRaise = EmitCondJump(BranchSense.LessOrEqual);
        var toOk2 = EmitUnconditionalJump(Operand.TargetAddr(-1));

        PatchTarget(toRaise, _code.Count);
        EmitRaise(_cfgDivZeroMask, t3, faultKind: (int)SynthesizedFault.DivideByZero);

        var ok = _code.Count;
        PatchTarget(toOk1, ok);
        PatchTarget(toOk2, ok);
    }

    private void EmitDivOverflowGuard(byte a, byte b, int widthBits, byte t1, byte t2, byte t3)
    {
        var fromMostNegative = widthBits == 32 ? 1L << 31 : long.MinValue;

        Overwrite(t1, Operand.Reg(b));
        Add(t1, Operand.Imm(Value.I64(1)));
        MarkFlagSetter();
        var toOk1 = EmitCondJump(BranchSense.Less);
        var toDividend = EmitCondJump(BranchSense.LessOrEqual);
        var toOk2 = EmitUnconditionalJump(Operand.TargetAddr(-1));

        PatchTarget(toDividend, _code.Count);
        Overwrite(t2, Operand.Reg(a));
        Add(t2, Operand.Imm(Value.I64(fromMostNegative)));
        MarkFlagSetter();
        var toOk3 = EmitCondJump(BranchSense.Less);
        var toRaise = EmitCondJump(BranchSense.LessOrEqual);
        var toOk4 = EmitUnconditionalJump(Operand.TargetAddr(-1));

        PatchTarget(toRaise, _code.Count);
        EmitRaise(ExceptionMask.Overflow(_seed), t3, faultKind: (int)SynthesizedFault.Overflow);

        var ok = _code.Count;
        PatchTarget(toOk1, ok);
        PatchTarget(toOk2, ok);
        PatchTarget(toOk3, ok);
        PatchTarget(toOk4, ok);
    }

    private void EmitCheckedBinary(byte dst, byte a, byte b, ENodeOp op, int widthBits)
    {
        byte result = Scratch(), t1 = Scratch(), t2 = Scratch(), t3 = Scratch();

        switch (op)
        {
            case ENodeOp.Add:
                Overwrite(result, Operand.Reg(a));
                _code.Add(Isa.Add(Operand.Reg(result), Operand.Reg(b)));
                break;
            case ENodeOp.Sub:
                SubFlags(result, a, b, t1);
                break;
            default:
                EmitMul(result, a, b);
                break;
        }

        if (!_disableChecks)
        {
            if (widthBits == 32)
            {
                EmitTruncate(t1, result, 32, true);
                SubFlags(t2, t1, result, t3);
                EmitRaiseIf(BranchSense.Less, BranchSense.LessOrEqual, t3);
            }
            else if (op == ENodeOp.Mul)
            {
                // A signed multiply fits exactly when the high half is the low half's sign repeated.
                byte hi = Scratch(), lo = Scratch(), ma = Scratch(), mb = Scratch(), t = Scratch();

                EmitMulWide(hi, lo, a, b);
                Overwrite(result, Operand.Reg(lo));

                // The signed high half is the unsigned one minus each factor masked by the other's sign. This machine's
                // shift is logical and a sign mask is therefore the negated top bit.
                Overwrite(ma, Operand.Reg(a));
                _code.Add(Isa.ShiftRight(Operand.Reg(ma), Operand.Imm(Value.I64(63))));
                NegInPlace(ma);
                Overwrite(mb, Operand.Reg(b));
                _code.Add(Isa.ShiftRight(Operand.Reg(mb), Operand.Imm(Value.I64(63))));
                NegInPlace(mb);

                Overwrite(t, Operand.Reg(b));
                AndInto(t, ma);
                NegInPlace(t);
                _code.Add(Isa.Add(Operand.Reg(hi), Operand.Reg(t)));

                Overwrite(t, Operand.Reg(a));
                AndInto(t, mb);
                NegInPlace(t);
                _code.Add(Isa.Add(Operand.Reg(hi), Operand.Reg(t)));

                Overwrite(t, Operand.Reg(lo));
                _code.Add(Isa.ShiftRight(Operand.Reg(t), Operand.Imm(Value.I64(63))));
                NegInPlace(t);

                // The difference ORed with its own negation has its sign bit set unless the difference is zero.
                EmitXor(t1, hi, t);
                Neg(t2, t1);
                EmitOr(t1, t1, t2);

                SubFlags(t2, t1, _layout.Zero, t3);
                var toRaiseMul = EmitCondJump(BranchSense.Less);
                var toOkMul = EmitUnconditionalJump(Operand.TargetAddr(-1));
                PatchTarget(toRaiseMul, _code.Count);
                EmitRaise(ExceptionMask.Overflow(_seed), t3, faultKind: (int)SynthesizedFault.Overflow);
                PatchTarget(toOkMul, _code.Count);
            }
            else
            {
                // t1 is the value whose sign bit is set exactly when the operation overflowed.
                if (op == ENodeOp.Add)
                {
                    EmitXor(t1, a, result);
                    EmitXor(t2, b, result);
                }
                else
                {
                    EmitXor(t1, a, b);
                    EmitXor(t2, a, result);
                }

                AndInto(t1, t2);

                // Only the sign bit decides. The test must be strictly below zero.
                SubFlags(t2, t1, _layout.Zero, t3);
                var toRaise = EmitCondJump(BranchSense.Less);
                var toOk = EmitUnconditionalJump(Operand.TargetAddr(-1));
                PatchTarget(toRaise, _code.Count);
                EmitRaise(ExceptionMask.Overflow(_seed), t3, faultKind: (int)SynthesizedFault.Overflow);
                PatchTarget(toOk, _code.Count);
            }
        }

        Overwrite(dst, Operand.Reg(result));
    }

    private void EmitRaiseIfNonZero(byte condition, int faultKind)
    {
        // Adding zero sets the flags. A subtraction of the zero register would cost one more scratch register.
        var scratch = Scratch();
        Overwrite(scratch, Operand.Reg(condition));
        _code.Add(Isa.Add(Operand.Reg(scratch), Operand.Imm(Value.I64(0))));
        MarkFlagSetter();

        // A predicate is zero or one here and the fault is skipped when it is zero.
        var toOk = EmitCondJump(BranchSense.LessOrEqual);
        EmitRaise(MaskFor(faultKind), scratch, faultKind: faultKind);
        PatchTarget(toOk, _code.Count);
    }

    private long MaskFor(int faultKind)
    {
        return (SynthesizedFault)faultKind switch
        {
            SynthesizedFault.DivideByZero => ExceptionMask.DivideByZero(_seed),
            SynthesizedFault.Overflow => ExceptionMask.Overflow(_seed),
            SynthesizedFault.NullReference => ExceptionMask.NullReference(_seed),
            SynthesizedFault.IndexOutOfRange => ExceptionMask.IndexOutOfRange(_seed),
            SynthesizedFault.InvalidCast => ExceptionMask.InvalidCast(_seed),
            SynthesizedFault.OutOfMemory => ExceptionMask.OutOfMemory(_seed),
            _ => throw new NotSupportedException(
                $"Synthesized fault {(SynthesizedFault)faultKind} has no declared exception chain to raise with.")
        };
    }

    private void EmitRaiseIf(BranchSense below, BranchSense atMost, byte scratch)
    {
        var toRaise1 = EmitCondJump(below);
        var toOk = EmitCondJump(atMost);
        var toRaise2 = EmitUnconditionalJump(Operand.TargetAddr(-1));

        PatchTarget(toRaise1, _code.Count);
        PatchTarget(toRaise2, _code.Count);
        EmitRaise(ExceptionMask.Overflow(_seed), scratch, faultKind: (int)SynthesizedFault.Overflow);

        PatchTarget(toOk, _code.Count);
    }

    private void EmitTrap(byte scratch)
    {
        _code.Add(Isa.Add(Operand.Reg(scratch),
            Operand.Mem(_layout.Zero, int.MaxValue)));
    }
}
