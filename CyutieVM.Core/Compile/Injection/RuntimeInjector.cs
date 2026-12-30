using AsmResolver.DotNet;
using AsmResolver.DotNet.Cloning;
using CyutieVM.Core.Compile.Depth;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Vm;
using CyutieVM.Core.Vm.Dispatch;
using CyutieVM.Core.Vm.Heap;
using CyutieVM.Core.Vm.Syscalls;
using CyutieVM.Core.Protection.Model;
using CyutieVM.Core.Vm.TinyVm;

namespace CyutieVM.Core.Compile.Injection;

/// <summary>Copies this compiler's runtime into the module being protected.</summary>
internal static partial class RuntimeInjector
{
    private const string ValueTaskSourceHolderName = "DissolvedValueTaskSource`1";

    // The shared framework of the release the protector runs on. Every release ships the same assemblies by name.
    private static readonly string FrameworkDirectory =
        Path.GetDirectoryName(typeof(object).Assembly.Location) ?? string.Empty;

    /// <summary>Copies the runtime into <paramref name="target" /> or emits the engine that replaces it.</summary>
    public static InjectedRuntime Inject(
        ModuleDefinition target,
        KeySchedule keys,
        string injectedNamespace,
        RuntimeNeeds needs,
        BoundaryLayout hostCallNumbering,
        InjectedNameStyle style = InjectedNameStyle.Chosen,
        IReadOnlyList<IProtectionStage>? additional = null,
        ProtectionPlan? plan = null,
        EngineEmission? emission = null)
    {
        if (emission is not null)
            return EmitRuntime(target, keys, needs, style, plan ?? ProtectionPlan.Default, emission);

        var runtime = RuntimeSource.OpenRuntimeAssembly();
        var injectable = RuntimeSource.InjectableTypes(runtime);

        var cloner = new MemberCloner(target, new InjectTypeClonerListener(target));
        foreach (var type in injectable) cloner.Include(type);
        var cloned = cloner.Clone();

        List<TypeDefinition> landed = [];
        foreach (var type in cloned.ClonedTopLevelTypes)
        {
            type.Namespace = injectedNamespace;
            landed.Add(type);
        }

        // Every member must be resolved before the rename removes this compiler's names from the copy.
        TypeDefinition TypeNamed(string name)
        {
            return injectable.FirstOrDefault(t => t.Name == name)
                   ?? throw new NotSupportedException(
                       $"The runtime this compiler injects has no {name} for a protected program to call.");
        }

        FieldDefinition FieldOf(TypeDefinition type, string name)
        {
            return (FieldDefinition)cloned.GetClonedMember(
                type.Fields.FirstOrDefault(field => field.Name == name)
                ?? throw new NotSupportedException(
                    $"The runtime this compiler injects has no {type.Name}.{name} and a body reading it cannot be "
                    + "written."));
        }

        // Run is overloaded and MemberNamed refuses such a name. The overload is chosen by its parameter count.
        MethodDefinition Running(TypeDefinition type)
        {
            foreach (var candidate in type.Methods)
                if (candidate.Name == nameof(ShapeRunner.Run) && candidate.Parameters.Count == 2)
                    return (MethodDefinition)cloned.GetClonedMember(candidate);

            throw new NotSupportedException(
                "An entry cannot be written because the injected variant has no Run taking a state and an address.");
        }

        static MethodDefinition MemberNamed(TypeDefinition type, string name)
        {
            var found = type.Methods.Where(m => m.Name == name).ToArray();
            if (found.Length == 1) return found[0];

            // Choosing one of several overloads could fail later as an invalid program with no hint of the ambiguity.
            throw new NotSupportedException(found.Length == 0
                ? $"The injected {type.Name} has no {name} for a protected program to call."
                : $"The injected {type.Name} has {found.Length} members named {name} and naming one does not choose "
                  + "one. Give them different names.");
        }

        var port = TypeNamed(nameof(Port));
        var hostCall = TypeNamed(nameof(Call));
        var offloading = needs.OffloadedCalcs is { Count: > 0 };

        var injected = new InjectedRuntime
        {
            CallDelegate = (TypeDefinition)cloned.GetClonedMember(hostCall),
            CallConstructor = (MethodDefinition)cloned.GetClonedMember(MemberNamed(hostCall, ".ctor")),
            Port = (TypeDefinition)cloned.GetClonedMember(port),
            In = (MethodDefinition)cloned.GetClonedMember(MemberNamed(port, nameof(Port.In))),
            Out = (MethodDefinition)cloned.GetClonedMember(MemberNamed(port, nameof(Port.Out))),
            VariantEntry = needs.UsesVariants
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(ShapeHost)), nameof(ShapeHost.Run)))
                : null,
            VariantStartHost = needs.UsesVariants
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(ShapeLibraryHost)),
                        nameof(ShapeLibraryHost.Start)))
                : null,
            VariantEnterHost = needs.UsesVariants || needs.Deepening
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(ShapeLibraryHost)),
                        nameof(ShapeLibraryHost.Enter)))
                : null,
            ShapeRunDelegate = needs.UsesVariants || needs.Deepening
                ? (TypeDefinition)cloned.GetClonedMember(TypeNamed(nameof(ShapeRun)))
                : null,
            ShapeRunConstructor = needs.UsesVariants || needs.Deepening
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(ShapeRun)), ".ctor"))
                : null,
            DepthEntry = needs.Deepening
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(DepthHost)), nameof(DepthHost.Run)))
                : null,
            DepthAndLevelEntry = needs.Deepening && needs.Levelling
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(DepthHost)), nameof(DepthHost.RunLevel)))
                : null,
            LevelEntry = needs.Levelling || needs.Deepening
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(DepthWrapper)), nameof(DepthWrapper.Enter)))
                : null,
            LevelEntryFlat = needs.Levelling || needs.Deepening
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(DepthWrapper)), nameof(DepthWrapper.EnterFlat)))
                : null,
            LevelStart = needs.Levelling
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(DepthWrapper)), nameof(DepthWrapper.Start)))
                : null,
            ShapeHostCall = needs.UsesVariants || needs.Deepening
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(Runs)), nameof(Runs.Cross)))
                : null,
            Raise = needs.Raising
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(SynthesizedExceptionFactory)),
                        nameof(SynthesizedExceptionFactory.Raise)))
                : null,
            Peek = needs.Addressing
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(Runs)), nameof(Runs.Peek)))
                : null,
            Poke = needs.Addressing
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(Runs)), nameof(Runs.Poke)))
                : null,
            CrossWords = needs.HostCallWords
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(Runs)), nameof(Runs.CrossWords)))
                : null,
            StateMachineHolder = needs.NeedsStateHolder
                ? (TypeDefinition)cloned.GetClonedMember(TypeNamed(nameof(DissolvedStateMachine)))
                : null,
            StateMachineHolderCtor = needs.NeedsStateHolder
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(DissolvedStateMachine)), ".ctor"))
                : null,
            ResumeStateMachine = needs.NeedsStateHolder
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(DissolvedStateMachine)),
                        nameof(DissolvedStateMachine.MoveNext)))
                : null,
            RehomeStateMachine = needs.NeedsStateHolder
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(DissolvedStateMachine)),
                        nameof(DissolvedStateMachine.SetStateMachine)))
                : null,

            ValueTaskSourceHolder = needs.PassesValueTaskSource
                ? (TypeDefinition)cloned.GetClonedMember(TypeNamed(ValueTaskSourceHolderName))
                : null,
            ValueTaskSourceHolderCtor = needs.PassesValueTaskSource
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(ValueTaskSourceHolderName), ".ctor"))
                : null,
            ValueTaskSourceMembers = needs.PassesValueTaskSource
                ? [
                    .. ((TypeDefinition)cloned.GetClonedMember(TypeNamed(ValueTaskSourceHolderName)))
                    .Methods.Where(member => member is not { IsConstructor: true, IsStatic: false })
                ]
                : [],
            UnmaskKey = needs.Instrumentation == InstrumentationResponse.Silent
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(InstrumentationGuard)), nameof(InstrumentationGuard.Unmask)))
                : null,
            RefuseInstrumentation = needs.Instrumentation == InstrumentationResponse.Loud
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(InstrumentationGuard)), nameof(InstrumentationGuard.ThrowIfInstrumented)))
                : null,
            ArmCollection = needs.Collecting
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(HeapSetup)), nameof(HeapSetup.PrepareHeap)))
                : null,
            RegisterCalcs = offloading
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(CalcHost)), nameof(CalcHost.Configure)))
                : null,
            EnterCalc = offloading
                ? (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(TypeNamed(nameof(CalcHost)), nameof(CalcHost.Enter)))
                : null,
            OffloadedCalcs = offloading
                ? [
                    .. needs.OffloadedCalcs!.Select(name => (MethodDefinition)cloned.GetClonedMember(
                        CalcOffload.FindByName(injectable, name)))
                ]
                : []
        };

        var bound = BoundKeyBytes.Choose(keys, injected.UnmaskKey);

        // This must run before anything walks or renames the copy. The walk must see the calls of the rewritten bodies.
        if (offloading)
            CalcOffloadRewrite.Apply(
                injected.OffloadedCalcs, injected.EnterCalc!,
                target.CorLibTypeFactory.Int64.Type);

        // These rewrites must run before any stage inlines or lifts the bodies. The state host rewrites share one seed
        // to make a build's members agree on the mask.
        var masking = keys.DiversificationSeed;

        // This rewrite must come first because every other one derives a value from it.
        var words = TypeNamed(nameof(Key));
        StateHostEmitter.RewriteChosenWord(
            target,
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(words, nameof(Key.Derive))),
            masking);

        var dispatch = TypeNamed(nameof(KeyedDispatch));
        StateHostEmitter.RewriteDispatchState(
            target,
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(dispatch, nameof(KeyedDispatch.Advance))),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(words, nameof(Key.Step))),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(words, nameof(Key.First))),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(words, nameof(Key.Second))),
            masking);

        var state = TypeNamed(nameof(MachineState));
        StateHostEmitter.Rewrite(
            target,
            (TypeDefinition)cloned.GetClonedMember(state),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(state, nameof(MachineState.Load))),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(state, nameof(MachineState.Store))),
            masking);

        StateHostEmitter.RewriteBand(
            target,
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(state, nameof(MachineState.CreateBand))),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(words, nameof(Key.Step))),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(words, nameof(Key.First))),
            masking);

        var geometry = TypeNamed(nameof(MemoryMap));
        var fileOf = TypeNamed(nameof(RegisterLayout));
        StateHostEmitter.RewriteState(
            target,
            (TypeDefinition)cloned.GetClonedMember(state),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(state, ".ctor")),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(words, nameof(Key.Step))),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(words, nameof(Key.First))),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(geometry, "get_FrameCeiling")),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(fileOf, "get_RegisterCount")),
            masking);

        var variant = TypeNamed(nameof(ShapeRunner));
        StateHostEmitter.RewriteLayout(
            target,
            (TypeDefinition)cloned.GetClonedMember(variant),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(variant, nameof(ShapeRunner.WriteArray))),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(variant, nameof(ShapeRunner.Load))),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(variant, nameof(ShapeRunner.Store))),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(geometry, "get_HeapCursorCell")),
            (MethodDefinition)cloned.GetClonedMember(
                MemberNamed(TypeNamed(nameof(HeapCollector)), nameof(HeapCollector.TakePlain))),
            MemoryMap.ArrayLengthOffset,
            MemoryMap.ArrayElementBase);

        var numbering = TypeNamed(nameof(BoundaryLayout));
        BoundaryEmitter.RewriteDispatch(
            target,
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(port, nameof(Port.Invoke))),
            FieldOf(port, "_boundary"),
            FieldOf(port, "_services"),
            FieldOf(port, "_externals"),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(port, nameof(Port.PassesRun))),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(port, "Arguments")),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(numbering, "get_FirstExternal")),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(hostCall, "Invoke")));

        // The register read and write are rewritten together because they must use the same algebra.
        BoundaryEmitter.RewriteRegisterEncoding(
            target,
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(port, "ReadRegister")),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(port, "WriteRegister")),
            FieldOf(port, "_registers"),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(fileOf, "MaskFor")),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(fileOf, "InvertMultiplier")),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(fileOf, "get_StepsAfterXor")),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(fileOf, "get_Multiplier")));

        BoundaryEmitter.RewriteForwarded(target, new BoundaryEmitter.ForwardedMembers
        {
            Draw = FieldOf(port, "_registers"),
            Numbering = FieldOf(port, "_boundary"),
            Fresh = (MethodDefinition)cloned.GetClonedMember(MemberNamed(port, nameof(Port.CreateRegisters))),
            IsHandle = (MethodDefinition)cloned.GetClonedMember(MemberNamed(port, nameof(Port.IsHandle))),
            HasRun = (MethodDefinition)cloned.GetClonedMember(MemberNamed(port, nameof(Port.PassesRun))),
            WritesRun = (MethodDefinition)cloned.GetClonedMember(MemberNamed(port, nameof(Port.WritesRun))),
            EntryArgument =
                (MethodDefinition)cloned.GetClonedMember(MemberNamed(port, nameof(Port.EntryArgument))),
            Arguments = (MethodDefinition)cloned.GetClonedMember(MemberNamed(port, "Arguments")),
            RegisterCount =
                (MethodDefinition)cloned.GetClonedMember(MemberNamed(fileOf, "get_RegisterCount")),
            NumberingIsHandle =
                (MethodDefinition)cloned.GetClonedMember(MemberNamed(numbering, nameof(BoundaryLayout.IsHandle))),
            NumberingHasRun =
                (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(numbering, nameof(BoundaryLayout.PassesRun))),
            NumberingWritesRun =
                (MethodDefinition)cloned.GetClonedMember(
                    MemberNamed(numbering, nameof(BoundaryLayout.WritesRun))),
            DrawEntryArgument =
                (MethodDefinition)cloned.GetClonedMember(MemberNamed(fileOf, nameof(RegisterLayout.EntryArgument))),
            Read = (MethodDefinition)cloned.GetClonedMember(MemberNamed(port, "ReadRegister"))
        });

        BoundaryEmitter.RewritePlain(new BoundaryEmitter.Plain
        {
            Numbering = FieldOf(port, "_boundary"),
            Types = FieldOf(port, "_types"),
            FramePointer = FieldOf(port, "_framePointer"),
            Faults = FieldOf(port, "_faults"),
            ReadsNumbering = (MethodDefinition)cloned.GetClonedMember(MemberNamed(port, "get_Numbering")),
            ReadsTypes = (MethodDefinition)cloned.GetClonedMember(MemberNamed(port, "get_Types")),
            ReadsFramePointer = (MethodDefinition)cloned.GetClonedMember(MemberNamed(port, "get_FramePointer")),
            BindsTypes = (MethodDefinition)cloned.GetClonedMember(MemberNamed(port, nameof(Port.Bind))),
            BindsFaults = (MethodDefinition)cloned.GetClonedMember(MemberNamed(port, nameof(Port.BindFaults)))
        });

        var picture = TypeNamed(nameof(Image));
        var layout = TypeNamed(nameof(HeaderLayout));
        ImageLayoutEmitter.Rewrite(
            target,
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(picture, nameof(Image.Build))),
            new ImageLayoutEmitter.ImageMembers
            {
                Of = (MethodDefinition)cloned.GetClonedMember(MemberNamed(layout, nameof(HeaderLayout.CellOf))),
                Band = (MethodDefinition)cloned.GetClonedMember(MemberNamed(layout, nameof(HeaderLayout.Band))),
                RegisterCount =
                    (MethodDefinition)cloned.GetClonedMember(MemberNamed(fileOf, "get_RegisterCount")),
                ReturnAddress =
                    (MethodDefinition)cloned.GetClonedMember(MemberNamed(fileOf, "get_ReturnAddress")),
                HeapCursorCell =
                    (MethodDefinition)cloned.GetClonedMember(MemberNamed(geometry, "get_HeapCursorCell")),
                HeapLimitCell =
                    (MethodDefinition)cloned.GetClonedMember(MemberNamed(geometry, "get_HeapLimitCell"))
            });

        var boundary = TypeNamed(nameof(Port));
        VariantEntryEmitter.Rewrite(
            target,
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(variant, nameof(ShapeRunner.Enter))),
            FieldOf(variant, "_port"),
            FieldOf(variant, "_state"),
            FieldOf(variant, "_registers"),
            FieldOf(TypeNamed(nameof(MachineState)), "registers"),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(boundary, nameof(Port.WriteRegister))),
            (MethodDefinition)cloned.GetClonedMember(
                MemberNamed(fileOf, nameof(RegisterLayout.EntryArgument))),
            Running(variant));

        // The packer and the unpacker of one build must agree on where each lane sits.
        var lanes = TypeNamed(nameof(LaneLayout));
        OrderEmitter.RewriteLanes(
            target,
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(lanes, nameof(LaneLayout.FromSeed))),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(lanes, "get_Canonical")),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(lanes, "Mix")),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(lanes, ".ctor")));

        OrderEmitter.RewriteTable(
            target,
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(dispatch, "Shuffle")),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(dispatch, nameof(KeyedDispatch.Advance))),
            KeyedDispatch.OpcodeCount);

        OrderEmitter.Rewrite(
            target,
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(layout, "ShuffleOrder")),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(layout, "IdentityOrder")),
            (MethodDefinition)cloned.GetClonedMember(MemberNamed(layout, "Mix")));

        var shaping = new RuntimeShaping(keys, injected.Roots, injected.RootTypes, style);

        var stages = RuntimeStageSet.For(needs, hostCallNumbering, additional);
        var pipeline = new RuntimeShapingPipeline(
            ProtectionRegistry.Of(stages.Stages), plan ?? ProtectionPlan.Default);

        pipeline.Run(landed, shaping);

        DropCompilerReference(target);
        return injected with
        {
            Binding = bound,
            Guards = new InjectedGuardReport
            {
                RemovedCount = stages.Guards.RemovedCount, RemainingRaises = stages.RaiseReport.RemainingRaises
            }
        };
    }

    /// <summary>Gives every framework reference the version of the module's <c>System.Runtime</c> reference.</summary>
    internal static void RetargetCoreLibrary(ModuleDefinition target)
    {
        var runtime = target.AssemblyReferences.FirstOrDefault(
            reference => reference.Name?.ToString() == "System.Runtime");

        if (runtime?.Version is not { } version) return;

        // References imported from the protector's own types have its release version and must be changed.
        foreach (var reference in target.AssemblyReferences.Where(IsFrameworkAssembly).ToList())
            reference.Version = version;
    }

    // Only assemblies the shared framework ships count. A package that shares the prefix keeps its own version.
    private static bool IsFrameworkAssembly(AssemblyReference reference)
    {
        return reference.Name?.ToString() is { } name && name.StartsWith("System.", StringComparison.Ordinal)
                                                      && File.Exists(Path.Combine(FrameworkDirectory, name + ".dll"));
    }

    private static void DropCompilerReference(ModuleDefinition target)
    {
        var compiler = typeof(Port).Assembly.GetName().Name;

        for (var i = target.AssemblyReferences.Count - 1; i >= 0; i--)
            if (target.AssemblyReferences[i].Name?.ToString() == compiler)
                target.AssemblyReferences.RemoveAt(i);
    }
}
