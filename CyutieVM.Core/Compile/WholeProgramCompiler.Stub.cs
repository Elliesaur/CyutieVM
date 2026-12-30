using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Depth;
using CyutieVM.Core.Compile.Builder;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Compile.Options;
using CyutieVM.Core.Compile.Regions;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Diagnostics;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Lift;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Boundary;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Executed;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Vm;
using MethodAttributes = AsmResolver.PE.DotNet.Metadata.Tables.MethodAttributes;
using TypeAttributes = AsmResolver.PE.DotNet.Metadata.Tables.TypeAttributes;

namespace CyutieVM.Core;

// The stub is the only code a protected module declares.
public sealed partial class WholeProgramCompiler
{
    private static void EmitFaultTable(
        CilInstructionCollection il, CorLibTypeFactory corlib, IReadOnlyDictionary<long, long>? bits)
    {
        if (bits is null || bits.Count == 0)
        {
            il.Add(CilOpCodes.Ldnull);
            il.Add(CilOpCodes.Ldnull);
            return;
        }

        long[] names = [.. bits.Keys];

        for (var half = 0; half < 2; half++)
        {
            il.Add(CilOpCodes.Ldc_I4, names.Length);
            il.Add(CilOpCodes.Newarr, corlib.Int64.Type);
            for (var at = 0; at < names.Length; at++)
            {
                il.Add(CilOpCodes.Dup);
                il.Add(CilOpCodes.Ldc_I4, at);
                il.Add(CilOpCodes.Ldc_I8, half == 0 ? names[at] : bits[names[at]]);
                il.Add(CilOpCodes.Stelem_I8);
            }
        }
    }

    private (string Namespace, InjectedRuntime Runtime) InjectStub(ModuleDefinition module)
    {
        var program = _core.Container;
        var externals = _core.Externals;
        var meaning = _core.Meaning;
        var statics = _settledLayout;
        var wrappers = _wrapperAddresses;
        var shellPrograms = _wrapperPrograms;
        var preserved = _preservedMethods;
        var isLibrary = _isLibrary;
        var levels = _assignment.Levels;
        var entryMethod = _entryMethod;
        var written = _fallbackSelection;
        var entries = DissolvedEntryPlan.For(
            _resumptionAddresses, _machineLevels, _core.TypeLayout, _isLibrary ? 0 : _options.Depth);

        // This project's mark names the stub and labels the entry of an artifact. The two chosen names belong to the
        // payload's container and carry no mark.
        var shape = RuntimeRenamer.DrawShape(_options.Keys, _options.NameStyle);
        var importer = module.DefaultImporter;
        var corlib = module.CorLibTypeFactory;

        // The host this entry calls is chosen first because the entry's signature depends on it.
        var deepening = _options.Depth > 0 && !isLibrary;
        var levelling = levels.Count > 0 && !isLibrary;
        var entering = !isLibrary && !deepening;

        // Read before the entry is written because the contents of the artifact depend on which engine runs.
        var running = RequireEngine();

        if (isLibrary && levels.Count > 0 && !running.Emits)
            throw new NotSupportedException(
                "This library places a method at a level but the written engine's library host stacks no level. Build "
                + "it with the generated engine.");

        // A whole program at a level has no heap for startup strings until its image exists. Without this check it
        // would fault inside a shape with no message. A placed method can take them.
        if (deepening && StartedWithArguments(entryMethod))
            throw new NotSupportedException(
                "This program reads what it was started with but a whole program at a level has no heap for those "
                + "strings until the level's image exists. Give a level only to the methods that need one.");

        var started = entering && StartedWithArguments(entryMethod);

        var stubType = new TypeDefinition(
            null,
            RuntimeRenamer.Marker,
            TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.Class,
            corlib.Object.Type);
        module.TopLevelTypes.Add(stubType);

        // A library's stub is the module initializer that the runtime runs. ECMA-335 fixes its name and type. An
        // executable's stub is an ordinary method that the entry point refers to.
        var stub = isLibrary
            ? MethodDefinition.CreateStaticConstructor(module)
            : new MethodDefinition(
                RuntimeRenamer.Marker,
                MethodAttributes.Public | MethodAttributes.Static,
                started
                    ? MethodSignature.CreateStatic(corlib.Int32, [corlib.String.MakeSzArrayType()])
                    : MethodSignature.CreateStatic(corlib.Int32));

        if (isLibrary)
            module.GetOrCreateModuleType().Methods.Add(stub);
        else
            stubType.Methods.Add(stub);

        var body = new CilMethodBody();
        stub.CilMethodBody = body;
        var il = body.Instructions;

        int[] indices = [.. externals.Calls.Keys.OrderBy(i => i)];
        ExternalCallInfo[] calls = [.. indices.Select(i => externals.Calls[i])];

        // Resolved before either side of the boundary is written.
        CrossedTargets.Raise(calls);

        // All three entry points are injected because reachability follows unused branches.
        var weaving = !deepening;

        // The reader of each container is decided before writing because opcodes are substituted per reader.
        var assignment = ContainerAssignment.For(
            _options.Variant, deepening || levelling ? _options.DeepestLevel : 0, weaving,
            _options.LevelOpcodes == LevelOpcodes.Encoded, _options.LevelBodies);

        var family = InnerInterpreter.For(_options, deepening || levelling, assignment);
        var interpreter = family.Entered;
        var stacked = family.Inner;

        var offloaded = CalcOffload.Build(_options);

        var needs = new RuntimeNeeds
        {
            FeedsNextLevel = _options.FeedsNextLevel,
            UsesVariants = weaving,
            Deepening = deepening,
            Levelling = levelling,
            Raising = written.NeedsFaults,
            Guarding = _options.Secret is not null,
            Addressing = written.NeedsMemory,
            HostCallWords = written.NeedsHostCall,
            Hardening = _options.Extraction == ExtractionPolicy.Hardening,
            Instrumentation = _options.Instrumentation,
            NeedsStateHolder = calls.Any(call => AsyncBuilderMarshal.NeedsHolder(call.Descriptor)),

            // Only a program that passes a value task source stores the holder for one.
            PassesValueTaskSource = externals.Calls.Values.Any(
                call => call.Reference.HostOperandSignature.Length > 0),
            RoundTripBodies = _options.RoundTripBodies,
            RoundTripPasses = _options.RoundTripPasses,
            MbaBudget = _options.MbaBudget,
            ConstantEncodingBudget = _options.ConstantEncodingBudget,
            NumberTricks = _options.FeedsNextLevel ? [] : _options.TrickPlan?.Numbers ?? [],
            OpaqueEdges = _options.OpaqueEdges,
            Dispersal = _options.Dispersal,
            Foldable = _options.Foldable,
            HardeningBudget = _options.HardeningBudget,
            OffloadedCalcs = _options.OffloadedCalcs,
            Collecting = !running.Emits && running.Accepts.CollectsHeap
        };

        var emission = GenerateEngine(
            running, module, shape.Namespace, program, externals, meaning, _core.Constants, statics,
            !isLibrary && shellPrograms.Count == 0);
        _positionsWritten = emission?.PositionsWritten ?? 0;

        var injected = RuntimeInjector.Inject(
            module, _options.Keys, shape.Namespace,
            needs,
            _options.Boundary,
            _options.NameStyle,
            _options.AdditionalProtectionStages,
            _options.Protections,
            emission);

        RejectReachedRaiseStub(injected);

        // Written beside the listing because the listing is written before the engine the placements belong to is
        // emitted.
        if (EngineInstruments.WritesPlacement && _options.DumpProgramTo is { } placedTo
                                                && injected.Engine is { } placing)
            PlacementDump.Write($"{placedTo}.places", meaning.Programs, placing.Drive);

        // Only these fitted descriptions can be given to a later build.
        if (EngineInstruments.WritesDescription && _options.DumpProgramTo is { } forms
                                                   && injected.Engine is { } described)
            File.WriteAllText($"{forms}.forms", FormDescription.SerializeEvery([described.Description]));

        var realised = new EngineOutput
        {
            Injected = injected,
            IsLibrary = isLibrary,
            Deepening = deepening,
            Levelling = levelling
        };

        var entry = running.EntryOf(realised);

        // Both entry arms apply these protections.
        var armour = AntiTamper.Of(injected);

        if (running.Emits)
        {
            // The thread the program runs on takes the breakpoints before anybody can. The result is asked for again
            // later.
            if (!isLibrary && injected.Engine?.Reading?.Watches.TakesBreakpoints is { } takes)
            {
                il.Add(CilOpCodes.Ldc_I8, 0L);
                il.Add(CilOpCodes.Call, takes);
                il.Add(CilOpCodes.Pop);
            }

            armour.Enter(il);
            if (isLibrary)
            {
                // The module initializer only sets up the engine. No export then overwrites what an earlier one left
                // behind.
                EngineEntry.WriteInitializer(il, entry, injected.Engine!, meaning.Programs);
            }
            else
            {
                EngineEntry.Enter(il, entry, injected.Engine!, meaning.Programs, started);
                module.ManagedEntryPointMethod = stub;
            }

            // A level's entry is entered by the engine above it that reads it as plain IL.
            if (!_options.FeedsNextLevel) BodyRegionWrap.Wrap(stub);
            armour.AssertWhole();

            // The emitted engine nests a host call per program call and its entry needs a thread with a deep stack. A
            // level's entry runs on that thread.
            if (!isLibrary && !_options.FeedsNextLevel)
                EntryThread.Wrap(
                    module, stub, entryMethod, _options.Keys, _options.NameStyle,
                    CompilesAhead() ? AheadCompiler.Write(stub, _options.Keys, _options.NameStyle) : null);

            EnterEachWrapper(injected.Engine!, shellPrograms, preserved);

            return (shape.Namespace, injected);
        }

        var getTypeFromHandle = importer.ImportMethod(
            typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle), [typeof(RuntimeTypeHandle)])!);

        // Comes first in the entry to end a run under instrumentation before a key is derived or a region is unwrapped.
        armour.Enter(il);

        // Stack neutral and placed before the program starts to make the calcs exist when the first caller in the
        // runtime needs one.
        if (offloaded is not null)
        {
            EmitPayload(module, stubType, il, offloaded.Blob, shape, "c");
            il.Add(CilOpCodes.Ldc_I4, offloaded.HeapBase);
            EmitPayload(module, stubType, il, offloaded.KeyMaterial, shape, "k");

            il.Add(CilOpCodes.Ldc_I4, offloaded.Addresses.Count);
            il.Add(CilOpCodes.Newarr, corlib.Int32.Type);
            for (var i = 0; i < offloaded.Addresses.Count; i++)
            {
                il.Add(CilOpCodes.Dup);
                il.Add(CilOpCodes.Ldc_I4, i);
                il.Add(CilOpCodes.Ldc_I4, offloaded.Addresses[i]);
                il.Add(CilOpCodes.Stelem_I4);
            }

            il.Add(CilOpCodes.Ldc_I4, offloaded.Level);
            EmitPayload(module, stubType, il, offloaded.Interpreter.Blob, shape, "e");
            il.Add(CilOpCodes.Ldc_I4, offloaded.Interpreter.HeapBase);
            EmitPayload(module, stubType, il, offloaded.Interpreter.KeyMaterial, shape, "f");
            il.Add(CilOpCodes.Ldc_I4, offloaded.Interpreter.HostCall);
            il.Add(CilOpCodes.Ldc_I4, offloaded.Interpreter.FetchCall);

            if (offloaded.Stacked is null) il.Add(CilOpCodes.Ldnull);
            else EmitPayload(module, stubType, il, offloaded.Stacked.Blob, shape, "g");

            // The shapes are built for the set the interpreter's own body is written in. A variant given none runs the
            // written ones that decode this machine's eight.
            FinishShapes(ShapeArrayEmitter.Emit(
                module, stubType, il, injected, offloaded.Interpreter.KeyMaterial, 1,
                RuntimeRenamer.DrawEmittedNames(_options.Keys, 1, "calc shapes", _options.NameStyle),
                (_options.Engine.AtLevel(1) with
                {
                    FusionPlan = _options.FusionPlan ?? FusionPlan.Unfilled(_options.FusedPositions)
                }).Built(),
                offloaded.Readings.Interpreters));

            il.Add(CilOpCodes.Call, injected.RegisterCalcs!);
        }

        // A collected heap is armed before the host starts the variant that writes it.
        if (injected.ArmCollection is { } arm)
        {
            il.Add(CilOpCodes.Ldc_I4,
                running.GeometryOf(statics, null).ConstantClassOrigin - statics.Memory.DefaultCells - statics.TotalCells);
            il.Add(CilOpCodes.Ldc_I4,
                running.Accepts.AllocCall
                ?? throw new InvalidOperationException("A collected heap has no host call for allocation."));
            il.Add(CilOpCodes.Ldc_I4, ObjectLayout.ExceptionSaveBase(statics.Memory, _options.Registers));
            il.Add(CilOpCodes.Ldc_I4, ObjectLayout.ExceptionSaveCells(_options.Registers));

            // A build with no level gets the wide heap the variant writes by default.
            il.Add(_options.ReachesALevel ? CilOpCodes.Ldc_I4_0 : CilOpCodes.Ldc_I4_1);
            il.Add(CilOpCodes.Call, arm);
        }

        // arg 0: the blob copied out of field data like an array initializer.
        EmitPayload(module, stubType, il, program.Write(assignment.Guest), shape, string.Empty);

        il.Add(CilOpCodes.Ldc_I4, indices.Length);
        il.Add(CilOpCodes.Newarr, corlib.Int32.Type);
        for (var i = 0; i < indices.Length; i++)
        {
            il.Add(CilOpCodes.Dup);
            il.Add(CilOpCodes.Ldc_I4, i);
            il.Add(CilOpCodes.Ldc_I4, indices[i]);
            il.Add(CilOpCodes.Stelem_I4);
        }

        var (thunkHolder, interleavedShapeNames, depthShapeNames) = BoundaryThunkTable.Emit(
            module, stubType, il, injected, calls, getTypeFromHandle, written, _options.Keys,
            _options.NameStyle, _options.Variant, entries, levels, _keepsABody, wrappers);

        static bool Survived(MethodDefinition one)
        {
            return one.DeclaringType is not null;
        }

        var traceable = _options.NameStyle == InjectedNameStyle.Traceable;
        var shellNames = RuntimeRenamer.DrawEmittedNames(_options.Keys, wrappers.Count, "wrappers", _options.NameStyle);
        var shellCounter = 0;
        foreach (var (wrapped, address) in wrappers.OrderBy(pair => pair.Value))
        {
            // Only the survival of the row matters. A placed method that nothing refers to is erased and entered by its
            // thunk. A row that a kept body refers to survives and the runtime refuses callers of a row with no body.
            if (wrapped.DeclaringType is null) continue;

            EntryWrapperEmitter.Rewrite(
                module, wrapped, injected, address, getTypeFromHandle,
                levels.TryGetValue(wrapped, out var level) ? level : deepening ? _options.Depth : 0);
            if (!preserved.Contains(wrapped) && !traceable)
                wrapped.Name = shellNames[shellCounter++];
        }

        if (_options.BodySplits)
        {
            RuntimeBodyDiversifier.Diversify([thunkHolder], _options.Keys);
            RuntimeBodyDiversifier.DiversifyMethods([.. wrappers.Keys.Where(Survived)], _options.Keys);
        }

        // The thunks and wrappers are not in the injected copy and get their branches here.
        RuntimeBranchHardener.HardenMethods(
            [.. thunkHolder.Methods, .. wrappers.Keys.Where(Survived)], _options.Keys,
            RuntimeBranchHardener.Boundary, TargetEngine.DrawsIdentities(_options),
            _options.IdentityPredicates);

        // Added after both passes. It gives every thunk and wrapper a body that a framework cannot rebuild because an
        // attacker looks there first.
        BodyRegionWrap.Wrap([.. thunkHolder.Methods, .. wrappers.Keys.Where(Survived)]);

        // arg 3: Type[] loaded by ldtoken. The array position is the index.
        int[] typeIndices = [.. externals.Types.Keys.OrderBy(i => i)];
        il.Add(CilOpCodes.Ldc_I4, typeIndices.Length);
        il.Add(CilOpCodes.Newarr, importer.ImportType(typeof(Type)));
        for (var i = 0; i < typeIndices.Length; i++)
        {
            il.Add(CilOpCodes.Dup);
            il.Add(CilOpCodes.Ldc_I4, i);
            il.Add(CilOpCodes.Ldtoken, importer.ImportType(externals.Types[typeIndices[i]].Descriptor));
            il.Add(CilOpCodes.Call, getTypeFromHandle);
            il.Add(CilOpCodes.Stelem_Ref);
        }

        // arg 4: this program's heap base.
        il.Add(CilOpCodes.Ldc_I4, statics.HeapBase);

        // arg 5: the key material that is empty when unprotected. It is emitted as bytes because a base64 string would
        // expose the mark.
        var keyMaterial = _options.EnableProtection ? _options.Keys.ToPortable() : [];

        // The emitted material is masked if the build asks to bind to a clean process. The runtime recovers the value
        // only when nothing it checks for is present.
        FieldDefinition? bound = null;
        if (armour.Binds is { } binding && keyMaterial.Length > 0)
        {
            bound = EmitPayload(module, stubType, il, binding.Masking(keyMaterial), shape, "k");
            binding.WriteMask(il);
            il.Add(CilOpCodes.Call, binding.Recovers);
            armour.Bound();
        }
        else
        {
            EmitPayload(module, stubType, il, keyMaterial, shape, "k");
        }

        // arg 6 and 7 only when weaving: how many shapes the regions are spread across and the shapes.
        if (weaving)
        {
            var slots = _options.Variant < 1 ? 1 : _options.Variant;
            il.Add(CilOpCodes.Ldc_I4, slots);
            FinishShapes(ShapeArrayEmitter.Emit(
                module, stubType, il, injected, keyMaterial, slots, interleavedShapeNames,
                _options.BuiltSet(), assignment.Guest));
        }

        // Host parameter defaults do not apply to IL callers.
        if (entering) il.Add(started ? CilOpCodes.Ldarg_0 : CilOpCodes.Ldnull);

        // args 6 onward only with depth: the interpreter's program, break, keys and host call, the level count, shapes
        // per level and the shapes. The interpreter has its own keys.
        if (deepening || levelling)
        {
            var entered = EmitPayload(module, stubType, il, interpreter!.Blob, shape, "d");
            il.Add(CilOpCodes.Ldc_I4, interpreter.HeapBase);

            // A level uses the entry's key material. It is loaded from the masked copy because an unmasked second copy
            // would let an attacker skip the binding check.
            if (bound is not null && interpreter.KeyMaterial.AsSpan().SequenceEqual(keyMaterial))
            {
                LoadPayload(module, il, bound, keyMaterial.Length);
                armour.Binds!.WriteMask(il);
                il.Add(CilOpCodes.Call, armour.Binds.Recovers);
            }
            else
            {
                EmitPayload(module, stubType, il, interpreter.KeyMaterial, shape, "i");
            }
            il.Add(CilOpCodes.Ldc_I4, interpreter.HostCall);
            il.Add(CilOpCodes.Ldc_I4, interpreter.FetchCall);

            if (deepening)
            {
                il.Add(CilOpCodes.Ldc_I4, _options.Depth);
                il.Add(CilOpCodes.Ldc_I4, _options.Variant < 1 ? 1 : _options.Variant);
            }

            // A level's shapes are generated against the interpreter's key material because its variant reads the
            // interpreter and seals its regions under that schedule.
            FinishShapes(ShapeArrayEmitter.Emit(
                module, stubType, il, injected, interpreter.KeyMaterial,
                _options.Variant, depthShapeNames, _options.Engine.AtLevel(1).Built(),
                assignment.Interpreters));

            // The break and host call indices of this program are the outermost one's.
            if (stacked is null) il.Add(CilOpCodes.Ldnull);
            else EmitPayload(module, stubType, il, stacked.Blob, shape, "s");

            // Only the bytes of the program reader are passed because break and call indices belong to the entered
            // member.
            if (family.ProgramReader is null || !levelling) il.Add(CilOpCodes.Ldnull);
            else if (ReferenceEquals(family.ProgramReader, interpreter))
                LoadPayload(module, il, entered, interpreter.Blob.Length);
            else EmitPayload(module, stubType, il, family.ProgramReader.Blob, shape, "u");
        }

        // The last argument of every host is the name hash and raise bit of each exception type. A fault that crosses a
        // host frame carries no mask and the boundary matches clauses with these.
        EmitFaultTable(il, corlib, _core.FaultBits);

        il.Add(CilOpCodes.Call, entry);
        if (!isLibrary)
        {
            il.Add(CilOpCodes.Conv_I4);
            module.ManagedEntryPointMethod = stub;
        }

        il.Add(CilOpCodes.Ret);

        // Nothing writes the entry's body after this.
        BodyRegionWrap.Wrap(stub);
        armour.AssertWhole();

        return (shape.Namespace, injected);
    }

    private void EnterEachWrapper(
        EngineApis engine,
        IReadOnlyDictionary<MethodDefinition, int> shellPrograms,
        IReadOnlySet<MethodDefinition> preserved)
    {
        if (shellPrograms.Count == 0) return;

        var traceable = _options.NameStyle == InjectedNameStyle.Traceable;
        var names = RuntimeRenamer.DrawEmittedNames(_options.Keys, shellPrograms.Count, "wrappers", _options.NameStyle);
        var counter = 0;
        List<MethodDefinition> written = [];
        foreach (var (wrapped, position) in shellPrograms.OrderBy(pair => pair.Value))
        {
            if (wrapped.DeclaringType is null) continue;

            if (!engine.Entries.TryGetValue(position, out var entry))
                throw new NotSupportedException(
                    $"'{wrapped.FullName}' is an entry this module publishes but the emitted engine wrote no entry for "
                    + $"the program at position {position} that enters it. The build's drive report says why.");

            EngineWrapper.Rewrite(wrapped, entry, engine.Intern, HostHandles.Behind(engine.Intern)?.Resolves);
            written.Add(wrapped);
            // A virtual member keeps its name because the name binds it to its slot.
            if (!preserved.Contains(wrapped) && !traceable && !wrapped.IsVirtual) wrapped.Name = names[counter++];
        }

        // A level's wrappers are read again by the compile above it that shapes the stack's boundary once.
        if (_options.FeedsNextLevel) return;

        if (_options.BodySplits) RuntimeBodyDiversifier.DiversifyMethods(written, _options.Keys);
        RuntimeBranchHardener.HardenMethods(
            written, _options.Keys, RuntimeBranchHardener.Boundary, TargetEngine.DrawsIdentities(_options),
            _options.IdentityPredicates);
        BodyRegionWrap.Wrap(written);
    }

    private EngineEmission? GenerateEngine(
        ITargetEngine running,
        ModuleDefinition module,
        string injectedNamespace,
        ProgramContainer program,
        ExternalResolver externals,
        MeaningLiftTally meaning,
        ConstantPool constants,
        StaticLayout statics,
        bool enteredOnce)
    {
        if (!running.Emits) return null;

        // Read where the lowering read it because a collected heap widens it.
        var memory = running.GeometryOf(statics, null).ConstantClassOrigin;
        var literals = PoolTexts(constants, memory);
        IReadOnlyCollection<int> sealedPrograms = _options.Secret is null ? [] : program.GuardedPrograms;
        var execution = KnobMeaning.Execution(_options);
        var executed = ExecutedRecords.Of(
            meaning.Programs, KnobMeaning.Executes(_options), sealedPrograms, execution.Withheld);
        var facts = meaning.Programs.Count > 0
            ? ProgramFacts.Scan(
                meaning.Programs, Boundaries.Services, literals, memory, program.GuardedCount,
                sealedPrograms: program.GuardedPrograms,
                executed: ExecutedRecords.WordsOf(meaning.Programs, executed, execution.Rotates)
                          + executed.Count(sealedPrograms.Contains))
            : null;
        // Fitting rewrites the forms. The watermark of the final engine is restored here.
        var description = running.Fitted(facts, meaning.Faults, externals.Calls.Count + 1);
        if (_options.EnableProtection)
            description = description.Watermarked(Watermark.Publish(_options.Keys, _options.Licence));

        var run = new SlotRun(0, Math.Max(1, _options.Variant));

        // The variant assignment divides the engine's program and must cover the longest lifted program.
        var longest = Math.Max(run.Count, program.Regions);
        foreach (var lifted in meaning.Programs) longest = Math.Max(longest, lifted.Operations.Count);

        return new EngineEmission
        {
            Module = module,
            Namespace = injectedNamespace,
            Description = description,
            Run = run,
            NameGenerator = NameGenerator.For(_options.Keys, _options.NameStyle),
            Variant = VariantAssignment.Choose(_options.Seed, run, longest),
            WorkFactor = _options.SecretRounds,
            Naming = _options.Keys.DiversificationSeed,
            Seed = _options.Seed,
            Guarded = program.GuardedCount,
            LockedPrograms = _options.Secret is { } secret
                ? new LockedPrograms(secret, program.GuardedPrograms)
                : LockedPrograms.None,
            Starts = HostEntryPosition.At,
            EnteredOnce = enteredOnce,
            Programs = meaning.Programs,
            Executed = executed,
            Execution = execution,
            Literals = literals,
            Runs = WriteRuns(constants, memory),
            Sign = BuildSignRun(memory),
            Heap = OpenHeap(statics, constants, memory),
            Collects = running.Accepts.CollectsHeap,
            Traces = EngineInstruments.Traces && !_options.FeedsNextLevel,
            RunByClr = !_options.FeedsNextLevel,
            HasAssembly = !_options.NativeAot,
            StrictBinding = _options.StrictBinding,
            Watches = Watches(),
            ExpectedAssemblies = _options.ExpectedAssemblies ?? [],
            Offers = _options.TrickPlan?.Offers ?? [],
            MasksValues = _options.MasksValues,
            NumbersBelow = _options.NumbersBelow,
            TypeTags = running.GeometryOf(statics, null).Tags.ToHashSet(),
            OptimizedAtOnce = _options.AntiDebugHolder is not null,
            Reached = facts is null
                ? HostPrograms.Nothing
                : HostPrograms.Of(meaning.Programs, facts.Reached),
            Resolved = meaning.Reached,
            Dissolved = meaning.Dissolved,
            Types = externals.Types.ToDictionary(named => named.Key, named => named.Value.Descriptor)
        };
    }

    private IReadOnlyList<PooledText> PoolTexts(ConstantPool constants, int memory)
    {
        List<PooledText> pooled = [];
        for (var at = 0; at < constants.Entries.Count; at++)
        {
            if (constants.Entries[at].Text is not { } text) continue;

            var run = constants.AddressOf(memory, at);
            pooled.Add(
                new PooledText(
                    ConstantPool.ObjectHandleOf(at, _options.Boundary), run + MemoryMap.ArrayLengthOffset,
                    run + MemoryMap.ArrayElementBase, text));
        }

        return pooled;
    }

    private static IReadOnlyList<PooledRun> WriteRuns(ConstantPool constants, int memory)
    {
        List<PooledRun> laid = [];
        for (var at = 0; at < constants.Entries.Count; at++)
            if (constants.Entries[at].Cells is { } cells)
                laid.Add(new PooledRun(constants.AddressOf(memory, at), cells));

        return laid;
    }

    private static HeapRange OpenHeap(StaticLayout statics, ConstantPool constants, int memory)
    {
        return new HeapRange(
            statics.Memory.HeapCursorCell,
            statics.HeapBase,
            statics.Memory.HeapLimitCell,
            constants.Limit(memory));
    }

    private static SignRun BuildSignRun(int memory)
    {
        return new SignRun(
            TextLayout.SignLengthAddress(memory),
            TextLayout.SignCharactersAddress(memory),
            TextLayout.SignCharacterCells);
    }

    private static void RejectReachedRaiseStub(InjectedRuntime injected)
    {
        if (injected.Engine is not { } engine) return;

        var reached = engine.Drive.Reasons.Keys
            .Where(reason => reason.Contains(HostPrograms.HostNote, StringComparison.Ordinal))
            .ToList();
        if (reached.Count == 0) return;

        throw new NotSupportedException(
            $"{reached.Count} reasons the drive would not write a program the host reaches. An artifact would raise "
            + "where the host runs it:"
            + string.Concat(reached.Select(reason => $"{Environment.NewLine}  {reason}")));
    }

    // A strict build measures some routines as they are compiled and native code is already compiled.
    private bool CompilesAhead()
    {
        return _options is { CompilesAhead: true, BindsStrictly: false, NativeAot: false };
    }

    private List<ProcessWatch> Watches()
    {
        var readers = _options.AntiDebug is AntiDebugLevel.Off ? Core.AntiDebugReaders.None : _options.AntiDebugReaders;
        if (_options.Instrumentation is InstrumentationResponse.Silent)
            readers |= Core.AntiDebugReaders.Hooks | Core.AntiDebugReaders.Profiler;

        List<ProcessWatch> watches = [];
        if ((readers & Core.AntiDebugReaders.Hooks) != 0)
        {
            watches.Add(ProcessWatch.Opened);
            if (_options.ExpectedAssemblies is not null) watches.Add(ProcessWatch.Loaded);
            if (_options.BindsStrictly)
            {
                watches.Add(ProcessWatch.Mapped);
                watches.Add(ProcessWatch.Compiler);
            }
        }

        if ((readers & Core.AntiDebugReaders.Profiler) != 0) watches.Add(ProcessWatch.Started);
        if ((readers & Core.AntiDebugReaders.Debugger) != 0)
        {
            watches.Add(ProcessWatch.Attached);
            if (_options.BindsStrictly) watches.Add(ProcessWatch.Breakpoints);
        }

        return watches;
    }
}
