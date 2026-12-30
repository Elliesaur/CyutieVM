using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.ExceptionHandling;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;
using CyutieVM.Core.Vm.Syscalls;

namespace CyutieVM.Core.Select.Instructions;

// Emits raise, unwind and cross-frame propagation.
internal sealed partial class CodeGenerator
{
    private void ArmProtectingDescriptor(byte reg)
    {
        Overwrite(reg, Operand.Reg(_layout.FramePointer));
        Add(reg, Operand.Imm(Value.I64(_cfgBlockProtectingDesc)));
        EmitStore(_layout.FramePointer, _cfgActiveHandlerOffset, reg);
    }

    private void JumpToUnwinder()
    {
        _cfgRaiseJumps.Add(EmitUnconditionalJump(Operand.TargetAddr(-1)));
    }

    private void JumpToPropagateRoutine()
    {
        _propagateJumps.Add(EmitUnconditionalJump(Operand.TargetAddr(-1)));
    }

    /// <summary>Jumps to the routine that resumes the raising frame for the second pass.</summary>
    internal void JumpToReplay()
    {
        _replayJumps.Add(EmitUnconditionalJump(Operand.TargetAddr(-1)));
    }

    private void EmitSearchStart()
    {
        var restart = Scratch();
        var placeholder = EmitPlaceholderImmediate(restart);
        EmitStore(_layout.Zero, ObjectLayout.RaiseRestartCell(_memory, _layout), restart);
        _recordJumps.Add(EmitUnconditionalJump(Operand.TargetAddr(-1)));
        CfgResolveCodeAddress(placeholder, _code.Count);
    }

    private void EmitSecondPassIfSearching(byte mode, byte limit, byte difference, byte spare)
    {
        LoadSafe(mode, _layout.Zero, ObjectLayout.SearchModeCell(_memory, _layout));
        Overwrite(limit, Operand.Imm(Value.I64(UnwindMode.Unwinding)));
        SubFlags(difference, limit, mode, spare);
        var leaves = EmitCondJump(BranchSense.LessOrEqual);
        EmitStore(_layout.Zero, ObjectLayout.MatchCell(_memory, _layout), _layout.Zero);
        JumpToReplay();
        PatchTarget(leaves, _code.Count);
    }

    private void EmitRaise(long? mask, byte scratch, byte? objectRegister = null, int? faultKind = null,
        byte? maskRegister = null)
    {
        // A raise with no mask and no mask register is a rethrow.
        var carriesMask = mask is not null || maskRegister is not null;
        var maskOperand = maskRegister is { } held ? Operand.Reg(held) : Operand.Imm(Value.I64(mask ?? 0));

        // An explicit throw supplies the object a handler binds. A synthesized fault creates it only on the faulting
        // path and a rethrow keeps the unwinder's cells. A raise with neither clears the cell.
        var raised = objectRegister;
        if (raised is null && faultKind is { } kind)
        {
            var kindReg = Scratch();
            Overwrite(kindReg, Operand.Imm(Value.I64(kind)));
            _code.Add(Isa.Syscall(
                Operand.Syscall(_boundary.MakeException), Operand.Reg(kindReg)));
            raised = _layout.ReturnAddress;
        }

        var intoHandlers = _cfgEhActive && (_cfgBlockProtectingDesc >= 0 || !carriesMask);
        var toCaller = !intoHandlers && _own is not null && !_isEntryMethod;

        // The record does not preserve the register a new exception arrives in.
        if (_cfgTwoPass && (intoHandlers || toCaller))
        {
            if (raised == _layout.ReturnAddress)
            {
                var copy = Scratch();
                SafeMoveReg(copy, _layout.ReturnAddress);
                raised = copy;
            }

            EmitSearchStart();
        }

        if (intoHandlers)
        {
            if (carriesMask)
            {
                ArmProtectingDescriptor(scratch);
                MovSafe(scratch, maskOperand);
                EmitStore(_layout.FramePointer, _cfgExceptionKeyOffset, scratch);
                EmitStore(_layout.FramePointer, _cfgExceptionObjectOffset,
                    raised ?? _layout.Zero);
            }

            JumpToUnwinder();
        }
        else if (toCaller)
        {
            if (carriesMask) Propagating(maskOperand, raised ?? _layout.Zero, scratch);
            else
            {
                LoadSafe(PropagateKeyRegister, _layout.FramePointer, _cfgExceptionKeyOffset);
                LoadSafe(PropagateObjectRegister, _layout.FramePointer, _cfgExceptionObjectOffset);
            }

            JumpToPropagateRoutine();
        }
        else
        {
            if (carriesMask) EmitLeaving(raised, null);
            else if (_cfgEhActive) EmitLeaving(null, _cfgExceptionObjectOffset);

            EmitTrap(scratch);
        }
    }

    private void EmitPendingExceptionCheck(Action? restoreAcrossCall)
    {
        var pending = Scratch();
        LoadSafe(pending, _layout.FramePointer, CallConvention.PendingExceptionOffset);
        byte pcmp = Scratch(), ptmp = Scratch();
        SubFlags(pcmp, pending, _layout.Zero, ptmp);
        var toExcNeg = EmitCondJump(BranchSense.Less);
        var toNormal = EmitCondJump(BranchSense.LessOrEqual);
        var toExcPos = EmitUnconditionalJump(Operand.TargetAddr(-1));

        var excStart = _code.Count;
        PatchTarget(toExcNeg, excStart);
        PatchTarget(toExcPos, excStart);

        // A callee's exception is a search already under way. A host method's is a fresh raise.
        var fresh = restoreAcrossCall is null;

        if (_cfgEhActive && _cfgBlockProtectingDesc >= 0)
        {
            if (_cfgTwoPass && fresh) EmitSearchStart();

            ArmProtectingDescriptor(Scratch());
            EmitStore(_layout.FramePointer, _cfgExceptionKeyOffset, pending);
            var pendingObject = Scratch();
            LoadSafe(pendingObject, _layout.FramePointer, CallConvention.PendingExceptionObjectOffset);
            EmitStore(_layout.FramePointer, _cfgExceptionObjectOffset, pendingObject);
            EmitStore(_layout.FramePointer, CallConvention.PendingExceptionOffset, _layout.Zero);
            restoreAcrossCall?.Invoke();
            JumpToUnwinder();
        }
        else if (!_isEntryMethod)
        {
            if (_cfgTwoPass && fresh) EmitSearchStart();

            Overwrite(PropagateKeyRegister, Operand.Reg(pending));
            LoadSafe(PropagateObjectRegister, _layout.FramePointer,
                CallConvention.PendingExceptionObjectOffset);
            JumpToPropagateRoutine();
        }
        else
        {
            if (_cfgTwoPass && !fresh)
                EmitSecondPassIfSearching(Scratch(), Scratch(), Scratch(), Scratch());

            EmitLeaving(null, CallConvention.PendingExceptionObjectOffset);
            EmitUnhandledHalt();
        }

        PatchTarget(toNormal, _code.Count);
        ResetScratch();
    }

    internal void EmitCfgRaiseTerminator(long? mask, byte? objectRegister, byte? maskRegister = null)
    {
        EmitRaise(mask, Scratch(), objectRegister, maskRegister: maskRegister);
    }

    /// <summary>Makes a zero divisor in a protected block raise for a CFG method that has handlers.</summary>
    internal void BeginCfgEh(int exceptionKeyOffset, int activeHandlerOffset, int exceptionObjectOffset,
        long divZeroMask)
    {
        _cfgEhActive = true;
        _cfgExceptionKeyOffset = exceptionKeyOffset;
        _cfgActiveHandlerOffset = activeHandlerOffset;
        _cfgExceptionObjectOffset = exceptionObjectOffset;
        _cfgDivZeroMask = divZeroMask;
    }

    internal void SetCfgProtectingDescriptor(int? descriptorFrameOffset)
    {
        _cfgBlockProtectingDesc = descriptorFrameOffset ?? -1;
    }

    internal void CfgEhUnhandled(byte scratch, int exceptionKeyOffset, int exceptionObjectOffset)
    {
        if (_isEntryMethod)
        {
            if (_cfgTwoPass)
            {
                var protocol = _layout.Protocol;
                EmitSecondPassIfSearching(protocol[0], protocol[1], protocol[2], protocol[3]);
            }

            EmitLeaving(null, exceptionObjectOffset);
            EmitTrap(scratch);
            return;
        }

        LoadSafe(PropagateKeyRegister, _layout.FramePointer, exceptionKeyOffset);
        LoadSafe(PropagateObjectRegister, _layout.FramePointer, exceptionObjectOffset);
        JumpToPropagateRoutine();
    }

    private void Propagating(Operand maskOperand, byte objectRegister, byte scratch)
    {
        if (objectRegister != PropagateKeyRegister)
        {
            Overwrite(PropagateKeyRegister, maskOperand);
            Overwrite(PropagateObjectRegister, Operand.Reg(objectRegister));

            return;
        }

        if (maskOperand is not { Kind: OperandKind.Register } held || held.Register != PropagateObjectRegister)
        {
            Overwrite(PropagateObjectRegister, Operand.Reg(objectRegister));
            Overwrite(PropagateKeyRegister, maskOperand);

            return;
        }

        var between = scratch != PropagateKeyRegister && scratch != PropagateObjectRegister
            ? scratch
            : _layout.Allocatable.First(one => one != PropagateKeyRegister && one != PropagateObjectRegister);
        Overwrite(between, Operand.Reg(objectRegister));
        Overwrite(PropagateKeyRegister, maskOperand);
        Overwrite(PropagateObjectRegister, Operand.Reg(between));
    }

    private void EmitLeaving(byte? objectRegister, int? objectOffset)
    {
        if (_cfgTwoPass) EmitStore(_layout.Zero, ObjectLayout.SearchModeCell(_memory, _layout), _layout.Zero);

        var run = ScratchRun(2);
        var carried = (byte)(run + 1);
        Overwrite(run, Operand.Imm(Value.I64(SynthesizedExceptionFactory.RaiseOnHost)));
        if (objectRegister is { } held) SafeMoveReg(carried, held);
        else if (objectOffset is { } offset) LoadSafe(carried, _layout.FramePointer, offset);

        _code.Add(Isa.Syscall(Operand.Syscall(_boundary.MakeException), Operand.Reg(run)));
    }

    private void EmitUnhandledHalt()
    {
        EmitStore(_layout.Zero, int.MaxValue, _layout.Zero);
    }

    private void EmitPropagateRoutineAndPatch()
    {
        if (_propagateJumps.Count == 0 || _own is not { } conv)
            return;

        var start = _code.Count;

        // Everything read through the old FP must be read before FP is overwritten.
        LoadSafe(PropagateScratchA, _layout.FramePointer, conv.SavedFpOffset);
        // The pending exception cell is at the same offset in every frame.
        EmitStore(PropagateScratchA, CallConvention.PendingExceptionOffset, PropagateKeyRegister);
        // The catching frame is not the raising one and a handler that names its exception variable binds the object
        // there.
        EmitStore(PropagateScratchA, CallConvention.PendingExceptionObjectOffset, PropagateObjectRegister);
        LoadSafe(PropagateScratchB, _layout.FramePointer, conv.SavedRaOffset);
        // This frame is abandoned and the frames a collection reads end where it began.
        if (_framesAreRead)
            EmitStore(_layout.Zero, ObjectLayout.FrameTopCell(_memory, _layout), _layout.FramePointer);
        SafeMoveReg(_layout.FramePointer, PropagateScratchA);
        EmitUnconditionalJump(Operand.TargetReg(PropagateScratchB));

        foreach (var jump in _propagateJumps)
            PatchTarget(jump, start);
    }

    private void EmitRecordRoutineAndPatch()
    {
        if (_recordJumps.Count == 0 || _own is not { } conv)
            return;

        var start = _code.Count;
        foreach (var jump in _recordJumps)
            PatchTarget(jump, start);

        var protocol = _layout.Protocol;
        byte a = protocol[0], b = protocol[1], difference = protocol[2], spare = protocol[3];
        var band = ObjectLayout.RaiseSaveBase(_memory, _layout);
        var modeCell = ObjectLayout.SearchModeCell(_memory, _layout);

        foreach (var register in _layout.Allocatable)
            EmitStore(_layout.Zero, band + register, register);

        // A raise from inside a filter traps.
        LoadSafe(a, _layout.Zero, modeCell);
        Overwrite(b, Operand.Imm(Value.I64(UnwindMode.Searching)));
        SubFlags(difference, a, b, spare);
        var idle = EmitCondJump(BranchSense.Less);
        var inFilter = EmitCondJump(BranchSense.LessOrEqual);
        var pastFilter = EmitUnconditionalJump(Operand.TargetAddr(-1));
        PatchTarget(inFilter, _code.Count);
        EmitTrap(a);

        var begin = _code.Count;
        PatchTarget(idle, begin);
        PatchTarget(pastFilter, begin);

        Overwrite(a, Operand.Imm(Value.I64(UnwindMode.Searching)));
        EmitStore(_layout.Zero, modeCell, a);
        Overwrite(a, Operand.Reg(_layout.FramePointer));
        EmitStore(_layout.Zero, ObjectLayout.RaiseFrameCell(_memory, _layout), a);
        Add(a, Operand.Imm(Value.I64(conv.FrameSize)));
        EmitStore(_layout.Zero, ObjectLayout.SearchTopCell(_memory, _layout), a);

        foreach (var register in _layout.Allocatable)
            LoadSafe(register, _layout.Zero, band + register);

        LoadSafe(_layout.ReturnAddress, _layout.Zero, ObjectLayout.RaiseRestartCell(_memory, _layout));
        EmitUnconditionalJump(Operand.TargetReg(_layout.ReturnAddress));
    }

    private void EmitReplayRoutineAndPatch()
    {
        if (_replayJumps.Count == 0)
            return;

        var start = _code.Count;
        foreach (var jump in _replayJumps)
            PatchTarget(jump, start);

        var a = _layout.Protocol[0];
        var band = ObjectLayout.RaiseSaveBase(_memory, _layout);

        Overwrite(a, Operand.Imm(Value.I64(UnwindMode.Unwinding)));
        EmitStore(_layout.Zero, ObjectLayout.SearchModeCell(_memory, _layout), a);

        // The frames of the search are above the resumed frame and a collection must still read them.
        if (_framesAreRead)
        {
            LoadSafe(a, _layout.Zero, ObjectLayout.SearchTopCell(_memory, _layout));
            EmitStore(_layout.Zero, ObjectLayout.FrameTopCell(_memory, _layout), a);
        }

        LoadSafe(_layout.FramePointer, _layout.Zero, ObjectLayout.RaiseFrameCell(_memory, _layout));
        foreach (var register in _layout.Allocatable)
            LoadSafe(register, _layout.Zero, band + register);

        LoadSafe(_layout.ReturnAddress, _layout.Zero, ObjectLayout.RaiseRestartCell(_memory, _layout));
        EmitUnconditionalJump(Operand.TargetReg(_layout.ReturnAddress));
    }
}
