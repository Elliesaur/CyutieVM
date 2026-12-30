using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Protection.Encoding;
using CyutieVM.Core.Select.Fixups;
using CyutieVM.Core.Select.Registers;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;
using ENode = CyutieVM.Core.EGraph.ENode;

namespace CyutieVM.Core.Select.Instructions;

// The call and return protocol. The caller computes the callee's frame base, writes the dynamic link and arguments,
// commits FP and jumps. The callee saves and restores its return address and callee-saved registers.
internal sealed partial class CodeGenerator
{
    private void EmitCall(ENode node)
    {
        // A devirtualized override uses its slot's convention. Its raw method index can give a different one.
        var calleeIndex = node.Aux;
        var calleeConventionId = _conventionIdOf(calleeIndex);
        var callee = CallConventionSelector.For(calleeConventionId, _seed,
            _argumentSlotsOf(calleeConventionId), _layout);
        var argCount = node.Children.Length - 1;
        EmitCallProtocol(node, argCount, callee, calleeIndex, null);
    }

    private void EmitCallVirt(ENode node)
    {
        var callee = CallConventionSelector.For(node.Aux, _seed, _argumentSlotsOf(node.Aux), _layout);
        var argCount = node.Children.Length - 2;
        var codeAddrReg = RegOf(node.Children[^2]);
        EmitCallProtocol(node, argCount, callee, -1, codeAddrReg);
    }

    /// <summary>
    ///     Emits a tail transfer. The target takes over this method's frame and returns to this method's caller.
    /// </summary>
    internal void EmitTailTransfer(int calleeIndex, IReadOnlyList<ValueHome> argumentHomes)
    {
        if (_own is not { } own)
            throw new NotSupportedException(
                "A jmp requires a method compiled as part of a program (Compiler.CompileProgram) to get each method's "
                + "own CallConvention.");
        if (_isEntryMethod)
            throw new UnsupportedIlException(null,
                "A jmp in the entry method would pass the host's own frame to another method; the CFG "
                + "backend falls back.");

        var calleeConventionId = _conventionIdOf(calleeIndex);
        var callee = CallConventionSelector.For(
            calleeConventionId, _seed, _argumentSlotsOf(calleeConventionId), _layout);

        ResetScratch();

        // The callee-saved registers must be restored here because the target saves its own set into this frame.
        foreach (var (reg, offset) in own.CalleeSaved)
            LoadSafe(reg, _layout.FramePointer, offset);

        // The target's argument registers must be reserved before any scratch is chosen.
        for (var i = 0; i < argumentHomes.Count; i++)
            if (callee.Arguments[i].Kind == LocationKind.Register)
                _usedRegisters.Add(callee.Arguments[i].Register);

        var argCopies = new byte[argumentHomes.Count];
        for (var i = 0; i < argumentHomes.Count; i++)
        {
            var copy = Scratch();
            if (argumentHomes[i].IsRegister) SafeMoveReg(copy, (byte)argumentHomes[i].Index);
            else CfgLoadSlot(copy, argumentHomes[i].Index);
            argCopies[i] = copy;
        }

        var dynamicLink = Scratch();
        LoadSafe(dynamicLink, _layout.FramePointer, own.SavedFpOffset);
        var returnAddress = Scratch();
        LoadSafe(returnAddress, _layout.FramePointer, own.SavedRaOffset);

        // The target's frame starts at this FP and can be larger than this method's.
        EmitFrameExtentGuard(_layout.FramePointer, callee.FrameSize + CallConventionSelector.ReservedCellCeiling);

        var target = Scratch();
        var placeholder = EmitPlaceholderImmediate(target);
        _methodAddresses.Add(new MethodAddressFixup(placeholder, calleeIndex));

        EmitStore(_layout.FramePointer, callee.SavedFpOffset, dynamicLink);
        for (var i = 0; i < argumentHomes.Count; i++)
            PlaceValue(callee.Arguments[i], argCopies[i], _layout.FramePointer);
        EmptyUnpassedArguments(callee, argumentHomes.Count, _layout.FramePointer);

        SafeMoveReg(_layout.ReturnAddress, returnAddress);
        EmitUnconditionalJump(Operand.TargetReg(target));
    }

    private void EmitFrameExtentGuard(byte frameBaseReg, int frameSize)
    {
        // The guard cell contains how far a state's frame limit is below the compiled one. It is zero for a state that
        // owns the whole frame band.
        long extent = frameSize - 1 - ObjectLayout.FrameLimit(_memory, _layout);
        var guard = Scratch();
        Add(guard, Operand.Mem(_layout.Zero, ObjectLayout.FrameGuardCell(_memory, _layout)));
        Add(guard, Operand.Reg(frameBaseReg));
        Add(guard, Operand.Imm(Value.I64(extent)));
        MarkFlagSetter();
        var toOk = EmitCondJump(BranchSense.Less);

        // A frame that would reach the ceiling traps on a load from the stack overflow sentinel. The cast and array
        // traps do not use that address.
        _code.Add(Isa.Add(Operand.Reg(guard),
            Operand.Mem(_layout.Zero, StackOverflowTrapAddress)));
        PatchTarget(toOk, _code.Count);
    }

    private void EmitCallProtocol(ENode node, int argCount, CallConvention callee, int calleeIndex,
        byte? indirectTargetReg)
    {
        if (_own is not { } own)
            throw new NotSupportedException(
                "Call requires a method compiled as part of a program (Compiler.CompileProgram) to get each method's "
                + "own CallConvention.");

        // The callee may reuse any register. Live values are saved while FP still points at this frame.
        var preserved = _savesAtCall.TryGetValue(node, out var p) ? p : [];
        foreach (var live in preserved)
            EmitStore(_layout.FramePointer, SlotOffset(_preserveSlots[live]), Reg(live));

        // The list for the CFG path includes values with no node. It is empty on the single graph path.
        IReadOnlyList<(byte Register, int Slot)> cfgPreserved =
            _cfgCallPreserves.TryGetValue(node, out IReadOnlyList<(byte, int)>? cp) ? cp : [];
        foreach (var (reg, slot) in cfgPreserved)
            EmitStore(_layout.FramePointer, SlotOffset(slot), reg);

        // The callee's argument registers are reserved before any scratch is chosen.
        for (var i = 0; i < argCount; i++)
            if (callee.Arguments[i].Kind == LocationKind.Register)
                _usedRegisters.Add(callee.Arguments[i].Register);

        byte? jumpReg = null;
        if (indirectTargetReg is { } target)
        {
            jumpReg = Scratch();
            Add(jumpReg.Value, Operand.Reg(target));
        }

        var calleeFp = Scratch();
        PlaceCalleeFrame(calleeFp, own);

        // The whole callee frame is checked against the limit because static fields sit just above it.
        EmitFrameExtentGuard(calleeFp, callee.FrameSize + CallConventionSelector.ReservedCellCeiling);

        EmitStore(calleeFp, callee.SavedFpOffset, _layout.FramePointer);

        EmitPathValue(calleeFp, callee);

        // Frame arguments must be stored before any argument register is written. Register arguments are staged in
        // scratch because placing one can overwrite another.
        for (var i = 0; i < argCount; i++)
            if (callee.Arguments[i].Kind != LocationKind.Register)
                PlaceValue(callee.Arguments[i], RegOf(node.Children[i]), calleeFp);

        List<(int Argument, byte Copy)> registerCopies = [];
        for (var i = 0; i < argCount; i++)
        {
            if (callee.Arguments[i].Kind != LocationKind.Register) continue;

            var copy = Scratch();
            Add(copy, Operand.Reg(RegOf(node.Children[i])));
            registerCopies.Add((i, copy));
        }

        foreach (var (argument, copy) in registerCopies)
            PlaceValue(callee.Arguments[argument], copy, calleeFp);

        EmptyUnpassedArguments(callee, argCount, calleeFp);

        SafeMoveReg(_layout.FramePointer, calleeFp);

        var raIndex = EmitPlaceholderImmediate(_layout.ReturnAddress);
        var jumpIndex = jumpReg is { } jr
            ? EmitUnconditionalJump(Operand.TargetReg(jr))
            : EmitUnconditionalJump(Operand.TargetAddr(0));
        var localReturnIndex = _code.Count;
        _fixups.Add(new CallFixup(raIndex, jumpIndex, calleeIndex, localReturnIndex, jumpReg is not null));

        // The setup's scratch is reclaimed first or the result read could exhaust the registers.
        ResetScratch();

        // A callee with no matching handler records the exception in this frame's pending cell and returns normally.
        // The return register is protected from the check's scratch.
        byte? protectedReturn =
            callee.ReturnValue.Kind == LocationKind.Register && !_baseUsed.Contains(callee.ReturnValue.Register)
                ? callee.ReturnValue.Register
                : null;
        if (protectedReturn is { } prr)
        {
            _usedRegisters.Add(prr);
            _baseUsed.Add(prr);
        }

        EmitPendingExceptionCheck(() =>
        {
            foreach (var live in preserved)
                LoadSafe(Reg(live), _layout.FramePointer, SlotOffset(_preserveSlots[live]));
            foreach (var (reg, slot) in cfgPreserved)
                LoadSafe(reg, _layout.FramePointer, SlotOffset(slot));
        });

        // The call may have overwritten any scratch. The callee frame base is computed again from the restored FP.
        if (callee.ReturnValue.Kind == LocationKind.FrameSlot)
        {
            var calleeFpAfterReturn = Scratch();
            PlaceCalleeFrame(calleeFpAfterReturn, own);
            LoadSafe(Reg(node), calleeFpAfterReturn, callee.ReturnValue.Offset);
        }
        else
        {
            SafeMoveReg(Reg(node), callee.ReturnValue.Register);
        }

        // The reloads come after the result is read so that the two cannot contend.
        foreach (var live in preserved)
            LoadSafe(Reg(live), _layout.FramePointer, SlotOffset(_preserveSlots[live]));

        // The call result's register is never in this set.
        foreach (var (reg, slot) in cfgPreserved)
            LoadSafe(reg, _layout.FramePointer, SlotOffset(slot));

        if (protectedReturn is { } prr2)
        {
            _baseUsed.Remove(prr2);
            _usedRegisters.Remove(prr2);
        }
    }

    private void PlaceCalleeFrame(byte calleeFp, CallConvention own)
    {
        if (_cfgInFilter)
        {
            LoadSafe(calleeFp, _layout.Zero, ObjectLayout.SearchTopCell(_memory, _layout));
            return;
        }

        Add(calleeFp, Operand.Reg(_layout.FramePointer));
        Add(calleeFp, Operand.Imm(Value.I64(own.FrameSize)));
    }

    private void EmitPathValue(byte calleeFp, CallConvention callee)
    {
        if (_pathValueOf is not { } valueOf || _own is null) return;

        var here = valueOf(_own.MethodId);
        var there = valueOf(callee.MethodId);

        var carried = Scratch();
        LoadSafe(carried, _layout.FramePointer, CallConvention.PathValueOffset);

        if (_pathMutationOf is not { } mutationOf)
        {
            Add(carried, Operand.Imm(Value.I64(unchecked(there - here))));
            EmitStore(calleeFp, CallConvention.PathValueOffset, carried);
            return;
        }

        var mutation = mutationOf(
            PathMutation.Site(_own.MethodId, callee.MethodId, _code.Count));

        // Builds the mask with the same steps the compiler applied.
        var mask = Scratch();
        var shifted = Scratch();
        Overwrite(mask, Operand.Reg(carried));
        foreach (var step in mutation.Steps)
        {
            Overwrite(shifted, Operand.Reg(mask));
            _code.Add(Isa.ShiftLeft(Operand.Reg(shifted), Operand.Imm(Value.I64(step.Shift))));

            switch (step.Op)
            {
                case PathStepOp.ShiftXor:
                    EmitXor(mask, mask, shifted);
                    break;
                case PathStepOp.ShiftOr:
                    EmitOr(mask, mask, shifted);
                    break;
                case PathStepOp.ShiftAdd:
                    Add(mask, Operand.Reg(shifted));
                    break;
                default:
                    _code.Add(Isa.Not(Operand.Reg(shifted)));
                    AndInto(mask, shifted);
                    break;
            }
        }

        // The operand is stored under the mask.
        var operand = Scratch();
        Overwrite(operand, Operand.Imm(Value.I64(mutation.CallSiteValue(here, there))));
        EmitXor(operand, operand, mask);

        if (mutation.Combine == PathCombine.Add) Add(carried, Operand.Reg(operand));
        else EmitXor(carried, carried, operand);

        EmitStore(calleeFp, CallConvention.PathValueOffset, carried);
    }

    private void EmitSyscall(ENode node)
    {
        var index = node.Aux;
        var argCount = node.Children.Length - 1;

        if (argCount == 0)
        {
            _code.Add(Isa.Syscall(Operand.Syscall(index)));
        }
        else
        {
            var argBase = ScratchRun(argCount);
            for (var i = 0; i < argCount; i++)
                Add((byte)(argBase + i), Operand.Reg(RegOf(node.Children[i])));
            _code.Add(Isa.Syscall(Operand.Syscall(index), Operand.Reg(argBase)));
        }

        // A throwing host method stores its mask in this frame's pending cell and returns. Runtime services never throw
        // across the boundary.
        if (!_disableChecks && index >= _boundary.FirstExternal)
            EmitPendingExceptionCheck(null);

        SafeMoveReg(Reg(node), _layout.ReturnAddress);
    }

    private void EmitReturn(IReadOnlyList<ENode> schedule)
    {
        if (schedule.Count == 0) return;

        var root = schedule[^1];
        var result = root.Op == ENodeOp.Return ? _choices[root.Children[0]] : root;

        // A spilled result is loaded again because its earlier reload has been released.
        var rootReg = _spillSlots.TryGetValue(result, out var resultSlot)
            ? ReloadFromSpill(resultSlot)
            : _registers[result];

        if (_own is not { } conv)
        {
            // RA may still contain the result of a host call and a bare add would sum the two.
            SafeMoveReg(_layout.ReturnAddress, rootReg);
            return;
        }

        EmitReturnEpilogue(conv, rootReg);
    }

    private void EmitReturnEpilogue(CallConvention conv, byte resultReg)
    {
        PlaceValue(conv.ReturnValue, resultReg, _layout.FramePointer);

        if (_isEntryMethod)
        {
            SafeMoveReg(_layout.ReturnAddress, resultReg);

            // The entry method is placed first and other methods' code follows it. Each return jumps to a placeholder
            // that is patched to the program's end.
            _haltJumpIndices.Add(EmitUnconditionalJump(Operand.TargetAddr(0)));
            return;
        }

        foreach (var (reg, offset) in conv.CalleeSaved)
            LoadSafe(reg, _layout.FramePointer, offset);

        LoadSafe(_layout.ReturnAddress, _layout.FramePointer, conv.SavedRaOffset);

        // This frame's base is the frame top that the caller runs under.
        if (_framesAreRead)
            EmitStore(_layout.Zero, ObjectLayout.FrameTopCell(_memory, _layout), _layout.FramePointer);

        var fpScratch = Scratch();
        Add(fpScratch, Operand.Mem(_layout.FramePointer, conv.SavedFpOffset));
        SafeMoveReg(_layout.FramePointer, fpScratch);

        EmitUnconditionalJump(Operand.TargetReg(_layout.ReturnAddress));
    }

    private void PlaceValue(ValueLocation loc, byte srcReg, byte frameBaseReg)
    {
        if (loc.Kind == LocationKind.Register)
            SafeMoveReg(loc.Register, srcReg);
        else
            EmitStore(frameBaseReg, loc.Offset, srcReg);
    }

    internal void EmitCfgPrologue()
    {
        if (_own is not { } conv) return;

        if (!_isEntryMethod)
        {
            if (_framesAreRead) EmptyOwnFrame(conv);

            EmitStore(_layout.FramePointer, conv.SavedRaOffset, _layout.ReturnAddress);
            foreach (var (reg, offset) in conv.CalleeSaved)
                EmitStore(_layout.FramePointer, offset, reg);
            // The frame may reuse the memory of an earlier call and an after-call check reads this cell.
            EmitStore(_layout.FramePointer, CallConvention.PendingExceptionOffset, _layout.Zero);

            if (_framesAreRead) EmptyRegisters(conv);
        }

        if (_framesAreRead) StoreFrameTop(conv);
    }

    private void EmptyOwnFrame(CallConvention conv)
    {
        HashSet<int> written = [conv.SavedFpOffset, CallConvention.PathValueOffset];
        foreach (var argument in conv.Arguments)
            if (argument.Kind == LocationKind.FrameSlot)
                written.Add(argument.Offset);

        for (var offset = 0; offset < conv.FrameSize; offset++)
            if (!written.Contains(offset))
                EmitStore(_layout.FramePointer, offset, _layout.Zero);
    }

    private void EmptyRegisters(CallConvention conv)
    {
        foreach (var register in _layout.Allocatable)
            if (!Arrives(conv, register))
                AndInto(register, _layout.Zero);
    }

    private void StoreFrameTop(CallConvention conv)
    {
        var free = _layout.Allocatable.First(register => !Arrives(conv, register));
        Overwrite(free, Operand.Reg(_layout.FramePointer));
        Add(free, Operand.Imm(Value.I64(conv.FrameSize)));
        EmitStore(_layout.Zero, ObjectLayout.FrameTopCell(_memory, _layout), free);
        AndInto(free, _layout.Zero);
    }

    private bool Arrives(CallConvention conv, byte register)
    {
        if (_isEntryMethod)
        {
            for (var at = 0; at < _layout.EntryArgumentCapacity; at++)
                if (_layout.EntryArgument(at) == register)
                    return true;

            return false;
        }

        foreach (var argument in conv.Arguments)
            if (argument.Kind == LocationKind.Register && argument.Register == register)
                return true;

        return false;
    }

    private void EmptyUnpassedArguments(CallConvention callee, int passed, byte frameBase)
    {
        if (!_framesAreRead) return;

        for (var at = passed; at < callee.Arguments.Count; at++)
            if (callee.Arguments[at].Kind == LocationKind.FrameSlot)
                EmitStore(frameBase, callee.Arguments[at].Offset, _layout.Zero);
    }

    internal void EmitCfgReturn(byte resultReg)
    {
        var conv = _own ?? throw new NotSupportedException("A CFG method requires its own CallConvention.");

        EmitReturnEpilogue(conv, resultReg);
    }
}
