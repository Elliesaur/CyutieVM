using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Select;
using CyutieVM.Core.Select.Instructions;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile.ExceptionHandling;

// The unwinder for a program that declares a filter. The first pass walks the frames, runs filters and skips every
// finally. The second pass replays the raise, running each finally on the way to the chosen clause.
internal static partial class UnifiedUnwinder
{
    public static int EmitTwoPassUnwinder(CodeGenerator gen, EhFrame frame, byte transferRegister)
    {
        var protocol = gen.Registers.Protocol;
        byte walk = protocol[0], a = protocol[1], b = protocol[2], s1 = protocol[3], s2 = protocol[4];
        var zero = gen.Registers.Zero;
        var framePointer = gen.Registers.FramePointer;
        var modeCell = ObjectLayout.SearchModeCell(gen.Memory, gen.Registers);
        var matchCell = ObjectLayout.MatchCell(gen.Memory, gen.Registers);

        var start = gen.CodeCount;

        for (var i = 0; i < EhFrame.SavedRegisterCount; i++)
            gen.EmitStore(framePointer, frame.SavedRegisterOffset(i), protocol[i]);

        gen.LoadSafe(walk, framePointer, frame.ActiveHandlerOffset);

        var loopTop = gen.CodeCount;

        gen.SubFlags(s1, walk, zero, s2);
        var walkLt = gen.EmitCondJump(BranchSense.Less);
        var walkEq = gen.EmitCondJump(BranchSense.LessOrEqual);
        gen.PatchTarget(walkLt, gen.CodeCount);

        var skips = new List<int>();
        var finallyJumps = new List<int>();
        var filterJumps = new List<int>();
        var foundJumps = new List<int>();

        // A finally is never a clause. It runs in the second pass and is passed over in the first.
        if (frame.RunsFinallys)
        {
            gen.LoadSafe(a, walk, DescKind);
            gen.Overwrite(b, Operand.Imm(Value.I64(KindFinally)));
            gen.SubFlags(s1, a, b, s2);
            var isClause = gen.EmitCondJump(BranchSense.Less);

            gen.LoadSafe(a, zero, modeCell);
            gen.Overwrite(b, Operand.Imm(Value.I64(UnwindMode.Unwinding)));
            gen.SubFlags(s1, a, b, s2);
            skips.Add(gen.EmitCondJump(BranchSense.Less));
            finallyJumps.Add(gen.EmitUnconditionalJump(Operand.TargetAddr(-1)));
            gen.PatchTarget(isClause, gen.CodeCount);
        }

        // The second pass takes only the clause the first pass recorded.
        gen.LoadSafe(a, zero, modeCell);
        gen.Overwrite(b, Operand.Imm(Value.I64(UnwindMode.Unwinding)));
        gen.SubFlags(s1, a, b, s2);
        var searching = gen.EmitCondJump(BranchSense.Less);

        gen.LoadSafe(a, zero, matchCell);
        gen.SubFlags(s1, walk, a, s2);
        skips.Add(gen.EmitCondJump(BranchSense.Less));
        var landing = gen.EmitCondJump(BranchSense.LessOrEqual);
        skips.Add(gen.EmitUnconditionalJump(Operand.TargetAddr(-1)));

        gen.PatchTarget(searching, gen.CodeCount);

        if (frame.RunsFilters)
        {
            gen.LoadSafe(a, walk, DescKind);
            gen.SubFlags(s1, a, zero, s2);
            var isCatch = gen.EmitCondJump(BranchSense.LessOrEqual);
            filterJumps.Add(gen.EmitUnconditionalJump(Operand.TargetAddr(-1)));
            gen.PatchTarget(isCatch, gen.CodeCount);
        }

        // The test is three-way because the intersection can have its top bit set.
        gen.LoadSafe(a, walk, DescTypeMask);
        gen.LoadSafe(b, framePointer, frame.ExceptionKeyOffset);
        gen.AndInto(a, b);
        gen.SubFlags(s1, a, zero, s2);
        foundJumps.Add(gen.EmitCondJump(BranchSense.Less));
        skips.Add(gen.EmitCondJump(BranchSense.LessOrEqual));
        foundJumps.Add(gen.EmitUnconditionalJump(Operand.TargetAddr(-1)));

        if (frame.RunsFilters)
        {
            // The filter runs as a subroutine of this frame. The search top is recorded so that a collection inside the
            // filter still reads those frames.
            gen.PatchTarget(filterJumps[0], gen.CodeCount);
            gen.EmitStore(framePointer, frame.ParkedWalkOffset, walk);

            var resumePlaceholder = gen.EmitPlaceholderImmediate(a);
            gen.EmitStore(framePointer, frame.FilterReturnOffset, a);
            gen.LoadSafe(transferRegister, walk, DescFilter);

            if (gen.FramesAreRead)
            {
                gen.LoadSafe(a, zero, ObjectLayout.SearchTopCell(gen.Memory, gen.Registers));
                gen.EmitStore(zero, ObjectLayout.FrameTopCell(gen.Memory, gen.Registers), a);
            }

            for (var i = 0; i < EhFrame.SavedRegisterCount; i++)
                gen.LoadSafe(protocol[i], framePointer, frame.SavedRegisterOffset(i));
            EmitParkMachineState(gen, frame, true, a);
            gen.EmitUnconditionalJump(Operand.TargetReg(transferRegister));

            gen.CfgResolveCodeAddress(resumePlaceholder, gen.CodeCount);
            EmitParkMachineState(gen, frame, false, a);
            gen.LoadSafe(walk, framePointer, frame.ParkedWalkOffset);
            gen.LoadSafe(a, framePointer, frame.FilterVerdictOffset);
            gen.SubFlags(s1, a, zero, s2);
            foundJumps.Add(gen.EmitCondJump(BranchSense.Less));
            skips.Add(gen.EmitCondJump(BranchSense.LessOrEqual));
            foundJumps.Add(gen.EmitUnconditionalJump(Operand.TargetAddr(-1)));
        }

        var next = gen.CodeCount;
        foreach (var skip in skips) gen.PatchTarget(skip, next);
        gen.LoadSafe(a, walk, DescEnclosing);
        gen.SafeMoveReg(walk, a);
        gen.PatchTarget(gen.EmitUnconditionalJump(Operand.TargetAddr(-1)), loopTop);

        // The first pass chose this clause. The second pass starts in the frame that raised.
        var found = gen.CodeCount;
        foreach (var jump in foundJumps) gen.PatchTarget(jump, found);
        gen.EmitStore(zero, matchCell, walk);
        gen.JumpToReplay();

        // The second pass reached the recorded clause.
        gen.PatchTarget(landing, gen.CodeCount);
        gen.EmitStore(zero, modeCell, zero);
        gen.LoadSafe(a, walk, DescEnclosing);
        gen.EmitStore(framePointer, frame.ActiveHandlerOffset, a);
        gen.LoadSafe(transferRegister, walk, DescHandler);
        for (var i = 0; i < EhFrame.SavedRegisterCount; i++)
            gen.LoadSafe(protocol[i], framePointer, frame.SavedRegisterOffset(i));
        gen.EmitUnconditionalJump(Operand.TargetReg(transferRegister));

        if (frame.RunsFinallys)
        {
            // A search made by the finally's callees overwrites the mode and the chosen clause. Both are written back
            // when it returns.
            var finallyStart = gen.CodeCount;
            foreach (var jump in finallyJumps) gen.PatchTarget(jump, finallyStart);

            gen.EmitStore(framePointer, frame.ParkedWalkOffset, walk);
            gen.LoadSafe(a, zero, matchCell);
            gen.EmitStore(framePointer, frame.SavedMatchOffset, a);

            var finallyResume = gen.EmitPlaceholderImmediate(a);
            gen.EmitStore(framePointer, frame.FinallyReturnOffset, a);
            gen.LoadSafe(transferRegister, walk, DescHandler);

            for (var i = 0; i < EhFrame.SavedRegisterCount; i++)
                gen.LoadSafe(protocol[i], framePointer, frame.SavedRegisterOffset(i));
            EmitParkMachineState(gen, frame, true, a);
            gen.EmitUnconditionalJump(Operand.TargetReg(transferRegister));

            gen.CfgResolveCodeAddress(finallyResume, gen.CodeCount);
            EmitParkMachineState(gen, frame, false, a);
            gen.Overwrite(a, Operand.Imm(Value.I64(UnwindMode.Unwinding)));
            gen.EmitStore(zero, modeCell, a);
            gen.LoadSafe(a, framePointer, frame.SavedMatchOffset);
            gen.EmitStore(zero, matchCell, a);
            gen.LoadSafe(walk, framePointer, frame.ParkedWalkOffset);
            gen.LoadSafe(a, walk, DescEnclosing);
            gen.SafeMoveReg(walk, a);
            gen.PatchTarget(gen.EmitUnconditionalJump(Operand.TargetAddr(-1)), loopTop);
        }

        gen.PatchTarget(walkEq, gen.CodeCount);
        gen.CfgEhUnhandled(a, frame.ExceptionKeyOffset, frame.ExceptionObjectOffset);

        return start;
    }
}
