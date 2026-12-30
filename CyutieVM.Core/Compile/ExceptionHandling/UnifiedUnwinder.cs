using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Select;
using CyutieVM.Core.Select.Instructions;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile.ExceptionHandling;

internal static partial class UnifiedUnwinder
{
    private const int DescKind = 0;
    private const int DescTypeMask = 1;
    private const int DescHandler = 2;
    private const int DescEnclosing = 3;
    private const int DescFilter = 4;

    private const long KindCatch = 0;

    private const long KindFilter = 1;

    private const long KindFinally = 2;

    /// <summary>Writes the handler descriptors into the frame in the prologue.</summary>
    public static IReadOnlyList<(Block Handler, int PlaceholderIndex)> EmitEnterProtected(
        CodeGenerator gen, EhFrame frame, byte scratch)
    {
        var placeholders = new List<(Block, int)>(frame.Handlers.Count);

        foreach (var desc in frame.Handlers)
        {
            var at = frame.DescriptorOffset(desc.Slot);

            gen.Overwrite(scratch, Operand.Imm(Value.I64(
                desc.IsFinally ? KindFinally : desc.FilterBlock is null ? KindCatch : KindFilter)));
            gen.EmitStore(gen.Registers.FramePointer, at + DescKind, scratch);

            gen.Overwrite(scratch, Operand.Imm(Value.I64(desc.CatchMask)));
            gen.EmitStore(gen.Registers.FramePointer, at + DescTypeMask, scratch);

            if (desc.EnclosingSlot < 0)
                gen.Overwrite(scratch, Operand.Imm(Value.I64(0)));
            else
                gen.EmitFramePointerPlus(scratch, frame.DescriptorOffset(desc.EnclosingSlot));
            gen.EmitStore(gen.Registers.FramePointer, at + DescEnclosing, scratch);

            var placeholder = gen.EmitPlaceholderImmediate(scratch);
            gen.EmitStore(gen.Registers.FramePointer, at + DescHandler, scratch);
            placeholders.Add((desc.HandlerBlock, placeholder));

            // A plain catch leaves the filter cell unwritten. Its kind tells the unwinder not to read it.
            if (desc.FilterBlock is { } filterBlock)
            {
                var filterPlaceholder = gen.EmitPlaceholderImmediate(scratch);
                gen.EmitStore(gen.Registers.FramePointer, at + DescFilter, scratch);
                placeholders.Add((filterBlock, filterPlaceholder));
            }
        }

        // Each fault site stores the address of its guarding descriptor in this cell.
        gen.Overwrite(scratch, Operand.Imm(Value.I64(0)));
        gen.EmitStore(gen.Registers.FramePointer, frame.ActiveHandlerOffset, scratch);

        return placeholders;
    }

    /// <summary>Appends the unwinder routine and returns the address every raise jumps to.</summary>
    public static int EmitUnwinder(CodeGenerator gen, EhFrame frame, byte transferRegister)
    {
        // No working register may be the frame pointer, the constant zero or the return address. The walk needs all
        // three.
        var protocol = gen.Registers.Protocol;
        byte walk = protocol[0], a = protocol[1], b = protocol[2], s1 = protocol[3], s2 = protocol[4];

        var start = gen.CodeCount;

        // The handler must see the registers as the fault left them.
        for (var i = 0; i < EhFrame.SavedRegisterCount; i++)
            gen.EmitStore(gen.Registers.FramePointer, frame.SavedRegisterOffset(i), protocol[i]);

        gen.LoadSafe(walk, gen.Registers.FramePointer, frame.ActiveHandlerOffset);

        var loopTop = gen.CodeCount;

        // A walk of 0 means the exception is unhandled.
        gen.SubFlags(s1, walk, gen.Registers.Zero, s2);
        var walkLt = gen.EmitCondJump(BranchSense.Less);
        var walkEq = gen.EmitCondJump(BranchSense.LessOrEqual);

        var testStart = gen.CodeCount;
        gen.PatchTarget(walkLt, testStart);

        // A filtered clause runs its predicate. That is user code and cannot run inline in the walk.
        var filterJumps = new List<int>();
        var finallyJumps = new List<int>();
        var verdictJumps = new List<int>();
        var verdictEmpty = -1;
        if (frame.RunsFilters || frame.RunsFinallys)
        {
            gen.LoadSafe(a, walk, DescKind);

            // A finally is not a clause and is tested first. It runs on the way past.
            if (frame.RunsFinallys)
            {
                gen.Overwrite(b, Operand.Imm(Value.I64(KindFinally)));
                gen.SubFlags(s1, a, b, s2);
                var isClause = gen.EmitCondJump(BranchSense.Less);
                finallyJumps.Add(gen.EmitUnconditionalJump(Operand.TargetAddr(-1)));
                gen.PatchTarget(isClause, gen.CodeCount);
            }

            if (frame.RunsFilters)
            {
                gen.SubFlags(s1, a, gen.Registers.Zero, s2);
                var isCatch = gen.EmitCondJump(BranchSense.LessOrEqual);
                filterJumps.Add(gen.EmitUnconditionalJump(Operand.TargetAddr(-1)));
                gen.PatchTarget(isCatch, gen.CodeCount);
            }
        }

        // The test is three-way because the intersection can have its top bit set.
        gen.LoadSafe(a, walk, DescTypeMask);
        gen.LoadSafe(b, gen.Registers.FramePointer, frame.ExceptionKeyOffset);
        gen.AndInto(a, b);
        gen.SubFlags(s1, a, gen.Registers.Zero, s2);
        var maskNegative = gen.EmitCondJump(BranchSense.Less);
        var maskEmpty = gen.EmitCondJump(BranchSense.LessOrEqual);
        var maskPositive = gen.EmitUnconditionalJump(Operand.TargetAddr(-1));

        if (frame.RunsFilters)
        {
            gen.PatchTarget(filterJumps[0], gen.CodeCount);
            gen.EmitStore(gen.Registers.FramePointer, frame.ActiveHandlerOffset, walk);

            var resumePlaceholder = gen.EmitPlaceholderImmediate(a);
            gen.EmitStore(gen.Registers.FramePointer, frame.FilterReturnOffset, a);
            gen.LoadSafe(transferRegister, walk, DescFilter);

            // The walk registers must be restored before the register file is parked.
            for (var i = 0; i < EhFrame.SavedRegisterCount; i++)
                gen.LoadSafe(protocol[i], gen.Registers.FramePointer,
                    frame.SavedRegisterOffset(i));
            EmitParkMachineState(gen, frame, true, a);
            gen.EmitUnconditionalJump(Operand.TargetReg(transferRegister));

            gen.CfgResolveCodeAddress(resumePlaceholder, gen.CodeCount);
            EmitParkMachineState(gen, frame, false, a);
            gen.LoadSafe(walk, gen.Registers.FramePointer, frame.ActiveHandlerOffset);
            gen.LoadSafe(a, gen.Registers.FramePointer, frame.FilterVerdictOffset);
            gen.SubFlags(s1, a, gen.Registers.Zero, s2);
            verdictJumps.Add(gen.EmitCondJump(BranchSense.Less));
            verdictEmpty = gen.EmitCondJump(BranchSense.LessOrEqual);
            verdictJumps.Add(gen.EmitUnconditionalJump(Operand.TargetAddr(-1)));
        }

        var nextStart = gen.CodeCount;
        if (verdictEmpty >= 0) gen.PatchTarget(verdictEmpty, nextStart);
        gen.PatchTarget(maskEmpty, nextStart);
        gen.LoadSafe(a, walk, DescEnclosing);
        gen.SafeMoveReg(walk, a);
        gen.PatchTarget(gen.EmitUnconditionalJump(Operand.TargetAddr(-1)), loopTop);

        var matchStart = gen.CodeCount;
        gen.PatchTarget(maskNegative, matchStart);
        gen.PatchTarget(maskPositive, matchStart);
        foreach (var verdict in verdictJumps) gen.PatchTarget(verdict, matchStart);
        gen.LoadSafe(a, walk, DescEnclosing);
        gen.EmitStore(gen.Registers.FramePointer, frame.ActiveHandlerOffset, a);
        gen.LoadSafe(transferRegister, walk, DescHandler);

        // The transfer register is neither a saved walk register nor a value's home. The handler address survives the
        // restore.
        for (var i = 0; i < EhFrame.SavedRegisterCount; i++)
            gen.LoadSafe(protocol[i], gen.Registers.FramePointer, frame.SavedRegisterOffset(i));
        gen.EmitUnconditionalJump(Operand.TargetReg(transferRegister));

        // The finally is called like an exit-path JSR. The walk then resumes at the enclosing descriptor.
        if (frame.RunsFinallys)
        {
            var finallyStart = gen.CodeCount;
            foreach (var jump in finallyJumps) gen.PatchTarget(jump, finallyStart);

            gen.EmitStore(gen.Registers.FramePointer, frame.ActiveHandlerOffset, walk);

            var finallyResume = gen.EmitPlaceholderImmediate(a);
            gen.EmitStore(gen.Registers.FramePointer, frame.FinallyReturnOffset, a);
            gen.LoadSafe(transferRegister, walk, DescHandler);

            // The finally is user code and must see the registers as the fault left them.
            for (var i = 0; i < EhFrame.SavedRegisterCount; i++)
                gen.LoadSafe(protocol[i], gen.Registers.FramePointer,
                    frame.SavedRegisterOffset(i));
            EmitParkMachineState(gen, frame, true, a);
            gen.EmitUnconditionalJump(Operand.TargetReg(transferRegister));

            gen.CfgResolveCodeAddress(finallyResume, gen.CodeCount);
            EmitParkMachineState(gen, frame, false, a);
            gen.LoadSafe(walk, gen.Registers.FramePointer, frame.ActiveHandlerOffset);
            gen.LoadSafe(a, walk, DescEnclosing);
            gen.SafeMoveReg(walk, a);
            gen.PatchTarget(gen.EmitUnconditionalJump(Operand.TargetAddr(-1)), loopTop);
        }

        var unhandled = gen.CodeCount;
        gen.PatchTarget(walkEq, unhandled);
        gen.CfgEhUnhandled(a, frame.ExceptionKeyOffset, frame.ExceptionObjectOffset);

        return start;
    }

    private static void EmitParkMachineState(CodeGenerator gen, EhFrame frame, bool save, byte scratch)
    {
        // The spill cells move through a register. The register band must be parked before them and restored after
        // them.
        if (save)
            foreach (var register in gen.Registers.Allocatable)
                gen.EmitStore(gen.Registers.Zero, ObjectLayout.ExceptionSaveBase(gen.Memory, gen.Registers) + register, register);

        for (var i = 0; i < frame.SpillCellCount; i++)
        {
            var cell = ObjectLayout.ExceptionSaveSpillBase(gen.Memory, gen.Registers) + i;
            if (save)
            {
                gen.LoadSafe(scratch, gen.Registers.FramePointer, frame.SpillBaseOffset + i);
                gen.EmitStore(gen.Registers.Zero, cell, scratch);
            }
            else
            {
                gen.LoadSafe(scratch, gen.Registers.Zero, cell);
                gen.EmitStore(gen.Registers.FramePointer, frame.SpillBaseOffset + i, scratch);
            }
        }

        if (!save)
            foreach (var register in gen.Registers.Allocatable)
                gen.LoadSafe(register, gen.Registers.Zero, ObjectLayout.ExceptionSaveBase(gen.Memory, gen.Registers) + register);
    }
}
