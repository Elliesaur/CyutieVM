using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit.Memory;

internal sealed class ManagedHeap
{
    private readonly HeapRange _opened;
    private readonly MethodDefinition _takes;
    private readonly MethodDefinition _collects;

    private ManagedHeap(ClonedHeap cloned, HeapRange opened, FieldDefinition held, MethodDefinition takes,
        MethodDefinition collects, MethodDefinition forces, bool forgets)
    {
        Cloned = cloned;
        _opened = opened;
        Holder = held;
        _takes = takes;
        _collects = collects;
        Forces = forces;
        Forgets = forgets;
    }

    public ClonedHeap Cloned { get; }

    public FieldDefinition Holder { get; }

    /// <summary>Gets the member a host call uses to force a collection.</summary>
    public MethodDefinition Forces { get; }

    /// <summary>Gets whether the host object table drops entries that a collection finds no use of.</summary>
    public bool Forgets { get; }

    public static bool Wanted(EngineEmission emission, bool isolates)
    {
        return UsesHeapRuns(emission) || (isolates && HasHostObjects(emission.Programs));
    }

    public static bool HasHostObjects(IReadOnlyList<MeaningProgram> programs)
    {
        foreach (var program in programs)
        {
            if (program.HostArguments.Any(held => held)) return true;

            foreach (var operation in program.Operations)
                if (operation is { Effect: MeaningEffect.Cross, Result.Type.IsReference: true })
                    return true;
        }

        return false;
    }

    public static bool UsesHeapRuns(EngineEmission emission)
    {
        foreach (var program in emission.Programs)
        foreach (var operation in program.Operations)
            if (string.Equals(operation.HostCall, EngineHostCalls.HeapTake, StringComparison.Ordinal))
                return true;

        return false;
    }

    public static void RefuseAnotherModel(EngineEmission emission)
    {
        if (emission.Heap is not { } heap) return;

        foreach (var program in emission.Programs)
        foreach (var operation in program.Operations)
        {
            var takesHeap = string.Equals(operation.HostCall, EngineHostCalls.HeapTake, StringComparison.Ordinal);
            if (emission.Collects && Bumps(operation, heap.CursorAt))
                throw new EmissionException(
                    $"{program.Named ?? $"Program {program.Id}"} bumps the heap's cursor in a build whose heap is "
                    + "collected. It would allocate outside the heap every other program collects.");

            if (!emission.Collects && takesHeap)
                throw new EmissionException(
                    $"{program.Named ?? $"Program {program.Id}"} calls a collected heap in a build that keeps its heap "
                    + "static. It would allocate outside the heap every other program bumps.");
        }
    }

    public static ManagedHeap Declare(IlTarget target, ClonedHeap cloned, HeapRange opened)
    {
        var module = target.Holder.DeclaringModule
                     ?? throw new EmissionException("This target's holder belongs to no module.");
        var corlib = module.CorLibTypeFactory;

        var held = new FieldDefinition(target.NextName(), EngineAccess.Field, cloned.HeapType);
        target.Holder.Fields.Add(held);

        var code = target.Initialising().CilMethodBody!.Instructions;
        var at = code.Count - 1;
        code.Insert(at, new CilInstruction(CilOpCodes.Ldc_I8, opened.Cursor));
        code.Insert(at + 1, new CilInstruction(CilOpCodes.Ldc_I8, opened.Limit));
        code.Insert(at + 2, new CilInstruction(CilOpCodes.Newobj, cloned.Opens));
        code.Insert(at + 3, new CilInstruction(CilOpCodes.Stsfld, held));

        var takes = new MethodDefinition(
            target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(corlib.UInt64, [corlib.UInt64]));
        var collects = new MethodDefinition(
            target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(corlib.Void));
        var forces = new MethodDefinition(
            target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(corlib.Void));
        target.Holder.Methods.Add(takes);
        target.Holder.Methods.Add(collects);
        target.Holder.Methods.Add(forces);
        target.Supply(EngineHostCalls.HeapTake, takes);

        var heap = new ManagedHeap(cloned, opened, held, takes, collects, forces, target.Forgets);
        target.Collected = heap;

        return heap;
    }

    /// <summary>
    ///     Writes the callee and the collection. Call this after every reader is emitted and entries are isolated.
    /// </summary>
    public void Write(IlTarget target, EngineBuild build, IsolatedSpace? space)
    {
        var access = build.Api(Requirement.Store).EntriesFor(StoredClasses.AddressableLocations);
        if (access.Count != 2)
            throw new EmissionException(
                $"A location's access declares a read and a write but this one declares {access.Count}.");

        var hosted = StoreSite.UseHosted(access, "heap reach");
        var reach = new HeapAccess(
            target, build, target.Expose(hosted[StoreRoutines.Read]), target.Expose(hosted[StoreRoutines.Write]));
        var forgetting = Forgets && target.Intern is { } mints ? HostHandles.Behind(mints)?.Forgetting : null;
        WriteTake(reach, target.Blocks, target.Defers ? forgetting : null);
        WriteForce(target.Blocks);
        WriteCollection(target, reach, target.Blocks, space, forgetting);
    }

    private static bool Bumps(MeaningOp operation, long cursorAt)
    {
        return operation.Effect is MeaningEffect.Read or MeaningEffect.Write
               && operation.Operands.Count > 0
               && operation.Operands[0] is { Lifetime: LifetimeClass.Constant } at
               && at.Bits == cursorAt
               && (operation.Effect is MeaningEffect.Read || operation.Result is null);
    }

    private void WriteTake(HeapAccess reach, ActivationBlocks? blocks, UnusedHandles? pressing)
    {
        var module = _takes.DeclaringModule!;
        var body = new CilMethodBody { InitializeLocals = true };
        _takes.CilMethodBody = body;
        var own = new CilLocalVariable(Cloned.StateSignature);
        var at = new CilLocalVariable(module.CorLibTypeFactory.Int64);
        var position = Word(body);
        var from = Word(body);
        var to = Word(body);
        body.LocalVariables.Add(own);
        body.LocalVariables.Add(at);

        var il = body.Instructions;
        pressing?.WritePressing(il, Forces);
        if (blocks?.BlockState is { } active) il.Add(CilOpCodes.Call, active);
        else il.Add(CilOpCodes.Ldnull);

        il.Add(CilOpCodes.Stloc, own);

        CilLocalVariable? current = null;
        if (blocks is not null)
        {
            current = new CilLocalVariable(blocks.Block);
            body.LocalVariables.Add(current);
            il.Add(CilOpCodes.Call, blocks.Current);
            il.Add(CilOpCodes.Stloc, current);
        }

        il.Add(CilOpCodes.Ldsfld, Holder);
        il.Add(CilOpCodes.Ldloc, own);
        il.Add(CilOpCodes.Callvirt, Cloned.Enters);

        var done = new CilInstruction(CilOpCodes.Leave, new CilInstructionLabel());
        var laying = new CilInstruction(CilOpCodes.Nop);
        var opens = il.Add(CilOpCodes.Ldsfld, Holder);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Callvirt, Cloned.Takes);
        il.Add(CilOpCodes.Stloc, at);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I8, 0L);
        il.Add(CilOpCodes.Bge, new CilInstructionLabel(laying));
        il.Add(CilOpCodes.Ldsfld, Holder);
        il.Add(CilOpCodes.Ldloc, own);
        il.Add(CilOpCodes.Callvirt, Cloned.Opening);
        il.Add(CilOpCodes.Call, _collects);
        il.Add(CilOpCodes.Ldsfld, Holder);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Callvirt, Cloned.Takes);
        il.Add(CilOpCodes.Stloc, at);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I8, 0L);
        il.Add(CilOpCodes.Bge, new CilInstructionLabel(laying));
        il.Add(CilOpCodes.Ldsfld, Holder);
        il.Add(CilOpCodes.Callvirt, Cloned.Limit);
        il.Add(CilOpCodes.Stloc, at);
        il.Add(CilOpCodes.Br, new CilInstructionLabel(done));

        il.Add(laying);
        il.Add(CilOpCodes.Ldsfld, Holder);
        il.Add(CilOpCodes.Callvirt, Cloned.LayFrom);
        il.Add(CilOpCodes.Stloc, from);
        il.Add(CilOpCodes.Ldsfld, Holder);
        il.Add(CilOpCodes.Callvirt, Cloned.LayTo);
        il.Add(CilOpCodes.Stloc, to);

        // No collection starts until a thread with a state record parks. Such a thread writes the range after releasing
        // the gate and a thread without one writes inside the gate.
        il.Add(CilOpCodes.Ldloc, own);
        il.Add(CilOpCodes.Brtrue, new CilInstructionLabel(done));
        Lay(reach, body, from, to, position, current);
        il.Add(done);

        var finishes = il.Add(CilOpCodes.Ldsfld, Holder);
        il.Add(CilOpCodes.Callvirt, Cloned.Leaves);
        il.Add(CilOpCodes.Endfinally);

        var past = il.Add(CilOpCodes.Ldsfld, Holder);
        il.Add(CilOpCodes.Callvirt, Cloned.Leaves);
        Lay(reach, body, from, to, position, current);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ret);
        ((CilInstructionLabel)done.Operand!).Instruction = past;

        body.ExceptionHandlers.Add(new CilExceptionHandler
        {
            HandlerType = CilExceptionHandlerType.Fault,
            TryStart = new CilInstructionLabel(opens),
            TryEnd = new CilInstructionLabel(finishes),
            HandlerStart = new CilInstructionLabel(finishes),
            HandlerEnd = new CilInstructionLabel(past)
        });

        body.SortExceptionHandlers();
    }

    private void Lay(HeapAccess reach, CilMethodBody body, CilLocalVariable from, CilLocalVariable to,
        CilLocalVariable position, CilLocalVariable? current)
    {
        var il = body.Instructions;
        var end = new CilInstructionLabel();
        var top = il.Add(CilOpCodes.Ldloc, from);
        il.Add(CilOpCodes.Ldloc, to);
        il.Add(CilOpCodes.Bge, end);
        il.Add(CilOpCodes.Ldloc, from);
        il.Add(CilOpCodes.Stloc, position);
        reach.PutNothing(body, position, current);
        il.Add(CilOpCodes.Ldloc, from);
        il.Add(CilOpCodes.Ldc_I8, 1L);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, from);
        il.Add(CilOpCodes.Br, new CilInstructionLabel(top));
        end.Instruction = il.Add(CilOpCodes.Nop);
    }

    private void WriteForce(ActivationBlocks? blocks)
    {
        var body = new CilMethodBody { InitializeLocals = true };
        Forces.CilMethodBody = body;
        var own = new CilLocalVariable(Cloned.StateSignature);
        body.LocalVariables.Add(own);

        var il = body.Instructions;
        var outside = new CilInstructionLabel();
        if (blocks?.BlockState is { } active)
        {
            il.Add(CilOpCodes.Call, active);
            il.Add(CilOpCodes.Stloc, own);
            il.Add(CilOpCodes.Ldloc, own);
            il.Add(CilOpCodes.Brfalse, outside);
        }
        else if (blocks is not null)
        {
            il.Add(CilOpCodes.Ret);
            Forces.CilMethodBody.Instructions.OptimizeMacros();

            return;
        }

        il.Add(CilOpCodes.Ldsfld, Holder);
        il.Add(CilOpCodes.Ldloc, own);
        il.Add(CilOpCodes.Callvirt, Cloned.Enters);

        var opens = il.Add(CilOpCodes.Ldsfld, Holder);
        il.Add(CilOpCodes.Ldloc, own);
        il.Add(CilOpCodes.Callvirt, Cloned.Opening);
        il.Add(CilOpCodes.Call, _collects);
        var done = new CilInstructionLabel();
        il.Add(CilOpCodes.Leave, done);

        var finishes = il.Add(CilOpCodes.Ldsfld, Holder);
        il.Add(CilOpCodes.Callvirt, Cloned.Leaves);
        il.Add(CilOpCodes.Endfinally);

        done.Instruction = il.Add(CilOpCodes.Ldsfld, Holder);
        il.Add(CilOpCodes.Callvirt, Cloned.Leaves);
        if (blocks is not null)
        {
            il.Add(CilOpCodes.Ldloc, own);
            il.Add(CilOpCodes.Callvirt, Cloned.Parks);
        }

        outside.Instruction = il.Add(CilOpCodes.Ret);

        body.ExceptionHandlers.Add(new CilExceptionHandler
        {
            HandlerType = CilExceptionHandlerType.Fault,
            TryStart = new CilInstructionLabel(opens),
            TryEnd = new CilInstructionLabel(finishes),
            HandlerStart = new CilInstructionLabel(finishes),
            HandlerEnd = done
        });

        body.SortExceptionHandlers();
    }

    private void WriteCollection(
        IlTarget target, HeapAccess reach, ActivationBlocks? blocks, IsolatedSpace? space, UnusedHandles? forgetting)
    {
        var module = _collects.DeclaringModule!;
        var corlib = module.CorLibTypeFactory;
        var body = new CilMethodBody { InitializeLocals = true };
        _collects.CilMethodBody = body;
        var il = body.Instructions;
        var marks = forgetting?.Marks;
        var word = Word(body);

        CilLocalVariable? current = null;
        if (blocks is not null)
        {
            current = new CilLocalVariable(blocks.Block);
            body.LocalVariables.Add(current);
            il.Add(CilOpCodes.Call, blocks.Current);
            il.Add(CilOpCodes.Stloc, current);
        }

        if (forgetting is not null) il.Add(CilOpCodes.Call, forgetting.Opens);

        var segments = reach.Segments(_opened, space);
        foreach (var segment in segments.Where(one => !one.Owned))
            Reached(reach, body, segment, current, marks);

        if (Forgets) target.WriteEveryStateWord(il, null, Rooting(marks));
        IReadOnlyList<RootRun> constants = marks is not null ? reach.Constants(space) : [];
        foreach (var run in constants.Where(one => !one.Owned))
            MarkedRun(reach, body, run, current, marks!);

        if (blocks is not null && (segments.Any(one => one.Owned) || constants.Any(one => one.Owned)))
        {
            var each = new CilLocalVariable(corlib.Int32);
            var block = new CilLocalVariable(blocks.Block);
            body.LocalVariables.Add(each);
            body.LocalVariables.Add(block);
            var tested = new CilInstruction(CilOpCodes.Ldloc, each);
            var finished = new CilInstruction(CilOpCodes.Nop);

            il.Add(CilOpCodes.Ldc_I4_0);
            il.Add(CilOpCodes.Stloc, each);
            il.Add(tested);
            il.Add(CilOpCodes.Ldsfld, Holder);
            il.Add(CilOpCodes.Callvirt, Cloned.StateCount);
            il.Add(CilOpCodes.Bge, new CilInstructionLabel(finished));
            il.Add(CilOpCodes.Ldsfld, Holder);
            il.Add(CilOpCodes.Ldloc, each);
            il.Add(CilOpCodes.Callvirt, Cloned.FakeFrameAt);
            il.Add(CilOpCodes.Callvirt, Cloned.Block);
            il.Add(CilOpCodes.Castclass, blocks.Block.ToTypeDefOrRef());
            il.Add(CilOpCodes.Stloc, block);

            foreach (var segment in segments.Where(one => one.Owned))
                Reached(reach, body, segment, block, marks);

            if (Forgets) target.WriteEveryStateWord(il, block, Rooting(marks));
            foreach (var run in constants.Where(one => one.Owned))
                MarkedRun(reach, body, run, block, marks!);

            il.Add(CilOpCodes.Ldloc, each);
            il.Add(CilOpCodes.Ldc_I4_1);
            il.Add(CilOpCodes.Add);
            il.Add(CilOpCodes.Stloc, each);
            il.Add(CilOpCodes.Br, new CilInstructionLabel(tested));
            il.Add(finished);
        }

        var position = new CilLocalVariable(corlib.UInt64);
        body.LocalVariables.Add(position);

        var traced = new CilInstruction(CilOpCodes.Nop);
        var tracing = il.Add(CilOpCodes.Ldsfld, Holder);
        il.Add(CilOpCodes.Callvirt, Cloned.Next);
        il.Add(CilOpCodes.Stloc, position);
        il.Add(CilOpCodes.Ldloc, position);
        il.Add(CilOpCodes.Ldc_I8, 0L);
        il.Add(CilOpCodes.Blt, new CilInstructionLabel(traced));
        reach.Read(body, LifetimeClass.Dynamic, position, current);
        il.Add(CilOpCodes.Stloc, word);
        Marked(il, word, marks);
        il.Add(CilOpCodes.Ldsfld, Holder);
        il.Add(CilOpCodes.Ldloc, word);
        il.Add(CilOpCodes.Callvirt, Cloned.Reaches);
        il.Add(CilOpCodes.Br, new CilInstructionLabel(tracing));
        il.Add(traced);

        il.Add(CilOpCodes.Ldsfld, Holder);
        il.Add(CilOpCodes.Callvirt, Cloned.Sweeps);
        if (forgetting is not null) il.Add(CilOpCodes.Call, forgetting.Sweeps);

        var cleared = new CilInstruction(CilOpCodes.Ret);
        var clearing = il.Add(CilOpCodes.Ldsfld, Holder);
        il.Add(CilOpCodes.Callvirt, Cloned.NextCleared);
        il.Add(CilOpCodes.Stloc, position);
        il.Add(CilOpCodes.Ldloc, position);
        il.Add(CilOpCodes.Ldc_I8, 0L);
        il.Add(CilOpCodes.Blt, new CilInstructionLabel(cleared));
        reach.PutNothing(body, position, current);
        il.Add(CilOpCodes.Br, new CilInstructionLabel(clearing));
        il.Add(cleared);
    }

    private void MarkedRun(HeapAccess reach, CilMethodBody body, RootRun run, CilLocalVariable? block, MethodDefinition marks)
    {
        var il = body.Instructions;
        var position = Word(body);
        var done = new CilInstruction(CilOpCodes.Nop);

        il.Add(CilOpCodes.Ldc_I8, run.From);
        il.Add(CilOpCodes.Stloc, position);
        var tested = il.Add(CilOpCodes.Ldloc, position);
        il.Add(CilOpCodes.Ldc_I8, run.To);
        il.Add(CilOpCodes.Bge_Un, new CilInstructionLabel(done));
        reach.Read(body, run.Lifetime, position, block);
        il.Add(CilOpCodes.Call, marks);
        Stepped(il, position, tested);
        il.Add(done);
    }

    private void Reached(
        HeapAccess reach, CilMethodBody body, RootRun run, CilLocalVariable? block, MethodDefinition? marks)
    {
        if (run.Running is { } running)
        {
            Walked(reach, body, running, block, marks);

            return;
        }

        var il = body.Instructions;
        var position = Word(body);
        var done = new CilInstruction(CilOpCodes.Nop);

        reach.WriteStart(il, run, block);
        il.Add(CilOpCodes.Stloc, position);
        var tested = il.Add(CilOpCodes.Ldloc, position);
        reach.WriteEnd(il, run, block);
        il.Add(CilOpCodes.Bge_Un, new CilInstructionLabel(done));
        if (run.PointedBy is { } pointed) WriteStop(reach, body, pointed, position, done, block);

        Rooted(reach, body, run.Lifetime, position, block, marks);
        Stepped(il, position, tested);
        il.Add(done);
    }

    private void WriteStop(
        HeapAccess reach,
        CilMethodBody body,
        RunningRecord running,
        CilLocalVariable position,
        CilInstruction done,
        CilLocalVariable? block)
    {
        var il = body.Instructions;
        var begins = Word(body);
        reach.WriteRunningRecord(body, running, block);
        il.Add(CilOpCodes.Stloc, begins);
        il.Add(CilOpCodes.Ldloc, position);
        var end = running.AddressableEndAt ?? throw new EmissionException("The running record declares no end.");
        var from = running.AddressableFrom ?? throw new EmissionException("The running record declares no run.");
        reach.WriteField(body, running, begins, end, block);
        il.Add(CilOpCodes.Ldc_I8, from);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Bge_Un, new CilInstructionLabel(done));
    }

    private void Walked(
        HeapAccess reach, CilMethodBody body, RunningRecord running, CilLocalVariable? block, MethodDefinition? marks)
    {
        var il = body.Instructions;
        var begins = Word(body);
        var depth = Word(body);
        var end = Word(body);
        var position = Word(body);
        var done = new CilInstruction(CilOpCodes.Nop);

        reach.WriteRunningRecord(body, running, block);
        il.Add(CilOpCodes.Stloc, begins);
        reach.WriteDepth(body, running, block);
        il.Add(CilOpCodes.Stloc, depth);

        var record = il.Add(CilOpCodes.Ldloc, depth);
        il.Add(CilOpCodes.Brfalse, new CilInstructionLabel(done));
        il.Add(CilOpCodes.Ldloc, begins);
        il.Add(CilOpCodes.Ldc_I8, running.From);
        il.Add(CilOpCodes.Blt_Un, new CilInstructionLabel(done));
        il.Add(CilOpCodes.Ldloc, begins);
        il.Add(CilOpCodes.Ldc_I8, running.To);
        il.Add(CilOpCodes.Bge_Un, new CilInstructionLabel(done));

        var held = new CilInstruction(CilOpCodes.Nop);
        il.Add(CilOpCodes.Ldloc, begins);
        reach.WriteField(body, running, begins, running.WidthAt, block);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, end);
        il.Add(CilOpCodes.Ldloc, end);
        il.Add(CilOpCodes.Ldc_I8, running.To);
        il.Add(CilOpCodes.Ble_Un, new CilInstructionLabel(held));
        il.Add(CilOpCodes.Ldc_I8, running.To);
        il.Add(CilOpCodes.Stloc, end);
        il.Add(held);

        var walked = new CilInstruction(CilOpCodes.Nop);
        il.Add(CilOpCodes.Ldloc, begins);
        il.Add(CilOpCodes.Ldc_I8, running.Fields);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, position);
        var tested = il.Add(CilOpCodes.Ldloc, position);
        il.Add(CilOpCodes.Ldloc, end);
        il.Add(CilOpCodes.Bge_Un, new CilInstructionLabel(walked));
        Rooted(reach, body, running.Lifetime, position, block, marks);
        Stepped(il, position, tested);
        il.Add(walked);

        reach.WriteField(body, running, begins, running.LinkAt, block);
        il.Add(CilOpCodes.Ldc_I8, running.Origin);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, begins);
        il.Add(CilOpCodes.Ldloc, depth);
        il.Add(CilOpCodes.Ldc_I8, 1L);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Stloc, depth);
        il.Add(CilOpCodes.Br, new CilInstructionLabel(record));
        il.Add(done);
    }

    private void Rooted(
        HeapAccess reach,
        CilMethodBody body,
        LifetimeClass lifetime,
        CilLocalVariable position,
        CilLocalVariable? block,
        MethodDefinition? marks)
    {
        var word = Word(body);
        reach.Read(body, lifetime, position, block);
        body.Instructions.Add(CilOpCodes.Stloc, word);
        Marked(body.Instructions, word, marks);
        body.Instructions.Add(CilOpCodes.Ldsfld, Holder);
        body.Instructions.Add(CilOpCodes.Ldloc, word);
        body.Instructions.Add(CilOpCodes.Callvirt, Cloned.Roots);
    }

    private Func<CilMethodBody, Action<CilInstructionCollection>> Rooting(MethodDefinition? marks)
    {
        return body =>
        {
            var word = Word(body);

            return code => RootedWord(code, word, marks);
        };
    }

    private void RootedWord(CilInstructionCollection il, CilLocalVariable word, MethodDefinition? marks)
    {
        il.Add(CilOpCodes.Stloc, word);
        Marked(il, word, marks);
        il.Add(CilOpCodes.Ldsfld, Holder);
        il.Add(CilOpCodes.Ldloc, word);
        il.Add(CilOpCodes.Callvirt, Cloned.Roots);
    }

    private static void Marked(CilInstructionCollection il, CilLocalVariable word, MethodDefinition? marks)
    {
        if (marks is null) return;

        il.Add(CilOpCodes.Ldloc, word);
        il.Add(CilOpCodes.Call, marks);
    }

    private static void Stepped(CilInstructionCollection il, CilLocalVariable position, CilInstruction tested)
    {
        il.Add(CilOpCodes.Ldloc, position);
        il.Add(CilOpCodes.Ldc_I8, 1L);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, position);
        il.Add(CilOpCodes.Br, new CilInstructionLabel(tested));
    }

    private CilLocalVariable Word(CilMethodBody body)
    {
        var local = new CilLocalVariable(_collects.DeclaringModule!.CorLibTypeFactory.UInt64);
        body.LocalVariables.Add(local);

        return local;
    }
}
