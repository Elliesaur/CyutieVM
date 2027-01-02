using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Protection.Model;
using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Diagnostics;
using CyutieVM.Core.Compile.Depth;
using CyutieVM.Core.Compile.Erasure;
using CyutieVM.Core.Compile.Fallbacks;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Compile.Options;
using CyutieVM.Core.Compile.ParserTricks;
using CyutieVM.Core.Compile.Regions;
using CyutieVM.Core.Compile.Scheduling;
using CyutieVM.Core.Compile.Shaping.Blocks;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Compile.Statics;
using CyutieVM.Core.Front.Arrays;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.AntiDebug;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Text;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Memory;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Protection.Encoding;
using CyutieVM.Core.Select.Lowering;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core;

/// <summary>
///     Virtualizes an entire module into one opaque blob and dissolves the user's types out of CLR metadata.
/// </summary>
public sealed partial class WholeProgramCompiler
{
    private const int LeastTargetRelease = 8;

    private CompileOptions _options;

    private ITargetEngine? _engine;

    private long _positionsWritten;

    private HostObjectTypes _values = HostObjectTypes.None;
    private HeldClasses _held;

    private readonly CompileForecast _forecast = new();

    private readonly CompileMemory _memory = new();

    private readonly GuardMembers _guards = new();

    private readonly IReadOnlyList<string> _levels = [];

    private bool _isLibrary;
    private IReadOnlyList<string> _concurrent = default!;
    private MethodDefinition _entryMethod = default!;
    private IReadOnlyDictionary<MethodDefinition, IMethodDefOrRef> _wrappers = default!;
    private IReadOnlySet<MethodDefinition> _preservedMethods = default!;
    private DepthAssignment _assignment = default!;
    private HashSet<MethodDefinition> _placedMethods = default!;
    private IReadOnlyCollection<MethodDefinition> _hardenedMethods = default!;
    private HashSet<MethodDefinition> _keepsABody = default!;
    private List<MethodDefinition> _wrappedMethods = default!;
    private List<MethodDefinition> _unsupported = default!;
    private IReadOnlyDictionary<TypeDefinition, MethodDefinition?[]> _resumptions = default!;
    private List<MethodDefinition> _trampolines = default!;
    private IReadOnlySet<MethodDefinition>? _selection;
    private IReadOnlySet<MethodDefinition> _unselectedMethods = default!;
    private RewriteContext _rewriting = default!;
    private IReadOnlySet<MethodDefinition> _refusedMethods = default!;
    private HashSet<MethodDefinition> _fellBack = default!;
    private Dictionary<MethodDefinition, int> _wrapperAddresses = default!;
    private Dictionary<MethodDefinition, int> _wrapperPrograms = default!;
    private IReadOnlyDictionary<TypeDefinition, int[]> _resumptionAddresses = default!;
    private IReadOnlyDictionary<TypeDefinition, int> _machineLevels = default!;
    private List<MethodDefinition> _exports = default!;
    private List<MethodDefinition> _methodsWithCode = default!;
    private IReadOnlyList<FallbackMethod> _fallbacks = default!;
    private UntypedFallbackSelection _fallbackSelection = default!;
    private ElementLayout? _elements;
    private ProgramNames _names = default!;
    private HashSet<TypeDefinition> _beforeStub = default!;
    private CompiledCore _core = default!;
    private StaticLayout _settledLayout = default!;

    private readonly Dictionary<FieldDefinition, ContestedStatic> _contestedBy =
        new(ReferenceEqualityComparer.Instance);

    private IReadOnlyDictionary<MethodDefinition, string> _hostRun = new Dictionary<MethodDefinition, string>();

    private AntiDebugInjection? _antiDebug;

    private CodeCopies _copies;
    private PathChooser? _paths;
    private IReadOnlyCollection<MethodDefinition> _earlyShims = [];

    private IReadOnlySet<MethodDefinition> _antiDebugRetained = new HashSet<MethodDefinition>();

    private StringRuns _strings = StringRuns.Unchanged;

    private readonly Dictionary<MethodDefinition, MethodDefinition> _unrun = new(ReferenceEqualityComparer.Instance);

    private string? _guardsFell;

    private IReadOnlyList<IReadOnlyList<MethodDefinition>> _demotions = [];

    private int _compiles;

    /// <summary>Initializes a new instance of the <see cref="WholeProgramCompiler" /> class.</summary>
    /// <param name="options">The compile options or <c>null</c> for the defaults.</param>
    public WholeProgramCompiler(CompileOptions? options = null)
    {
        _options = options ?? new CompileOptions();
    }

    internal WholeProgramCompiler(CompileOptions options, IReadOnlyList<string> levels)
    {
        _options = options;
        _levels = levels;
    }

    /// <summary>Virtualizes a module in place.</summary>
    /// <param name="module">The module to virtualize in place.</param>
    /// <returns>The written module, the diagnostics and a report of counts.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="module" /> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">
    ///     Occurs when a protected build is given an explicit seed or a selection leaves out the module's entry point.
    /// </exception>
    /// <exception cref="NotSupportedException">
    ///     Occurs when the target or a combination of options is not supported. The message says what to change.
    /// </exception>
    /// <example>
    ///     <code>
    ///     var module = ModuleDefinition.FromFile("Program.dll");
    ///     var result = new WholeProgramCompiler(new CompileOptions
    ///     {
    ///         Keys = KeySchedule.ForNewBuild(licenseeId),
    ///         EnableProtection = true
    ///     }).Protect(module);
    ///
    ///     foreach (var refusal in result.Diagnostics.OfType&lt;MethodRefusal&gt;())
    ///         Console.WriteLine(refusal);
    ///
    ///     Console.WriteLine($"{result.Report.MethodsVirtualized} virtualized, "
    ///         + $"{result.Report.MethodsRefused} kept as CLR code");
    ///
    ///     result.Write("Program.protected.dll");
    ///     </code>
    /// </example>
    public ProtectionResult Protect(ModuleDefinition module)
    {
        if (module is null) throw new ArgumentNullException(nameof(module));

        // Runs first because everything below may look for a library the program refers to.
        ReferencedLibraries.Of(module);

        RefuseUnsupportedTarget(module);
        RefuseFrameMethodReads(module);
        RefuseMissingIntegrity();
        if (_options is { NativeAot: true, BindsStrictly: true })
            throw new NotSupportedException(
                "Strict binding reads how the runtime compiles the program but a program published with Native AOT is "
                + "compiled already. Choose one of the two.");

        if (_options.BindsStrictly
            && module.OriginalTargetRuntime.Version.Major is < PointerReadings.Oldest or > PointerReadings.Newest)
            throw new NotSupportedException(
                "Strict binding calls private members of the runtime whose names are known only for .NET "
                + $"{PointerReadings.Oldest} to {PointerReadings.Newest}. The assembly targets "
                + $"{module.OriginalTargetRuntime}.");

        if (_options.NativeAot)
            _options = _options with { AntiDebugReaders = _options.AntiDebugReaders & Core.AntiDebugReaders.Native };

        _options = _options with { ExpectedAssemblies = ExpectedAssemblies.Of(module) };

        // Created first to make an unknown trick name fail before the compile.
        var tricks = ParserTrickPlan.Create(_options);
        _options = _options with { TrickPlan = tricks };

        _options = _options with { ProgramChanges = FindProgramChanges() };

        // A caller that names the members to preserve has decided what other assemblies may use.
        var surface = module.ManagedEntryPointMethod is null && _options.PreservedMethods is null
            ? LibrarySurface.Of(module)
            : null;

        var program = LevelChain.Applies(_options) ? LevelChain.Protect(module, _options) : Compile(module);
        RejectRuntimeCalls(program.Module);
        surface?.AssertKept(program.Module);
        program.ParserTricks = tricks;

        return new ProtectionResult(program);
    }

    // This compiler's own library does not ship. A call to it only means something to the engine.
    private static void RejectRuntimeCalls(ModuleDefinition module)
    {
        var library = typeof(RunValue).Assembly.GetName().Name;
        foreach (var method in module.GetAllTypes().SelectMany(type => type.Methods))
            if (method.CilMethodBody?.Instructions.FirstOrDefault(instruction =>
                    instruction.Operand is IMethodDescriptor { DeclaringType.Scope.Name: { } scope }
                    && scope == library) is { } call)
                throw new NotSupportedException(
                    $"'{method.FullName}' stays CLR code and calls {call.Operand}. Only the engine can answer that.");
    }

    // Decided by the first compile before any body is dropped from the module. Every compile and every untyped body
    // then lays an array out alike.
    private ElementLayout ElementsOf(ModuleDefinition module)
    {
        return _elements ??= ElementLayout.Of(module);
    }

    private void RefuseMissingIntegrity()
    {
        var guarded = _options.AntiDebug != AntiDebugLevel.Off ? "Anti-debug" : "A build with parser tricks";
        if (_options.AntiDebug == AntiDebugLevel.Off && _options.ParserTricks.Count == 0) return;

        if (_options.NativeAot && _options.ParserTricks.Count > 0)
            throw new NotSupportedException(
                "Parser tricks change the metadata of the assembly. The Native AOT compiler has to read that metadata "
                + "and the program it writes has none. Leave them out.");

        if (_options.HasIntegrity) return;

        throw new NotSupportedException(
            $"{guarded} needs the '{ProtectionRegistry.Integrity}' protection. That protection makes the program's "
            + "numbers depend on the bytes of the image. Without it an edit on disk removes the protection unseen.");
    }

    private static void RefuseUnsupportedTarget(ModuleDefinition module)
    {
        var target = module.OriginalTargetRuntime;
        if (target.IsNetCoreApp && target.Version.Major >= LeastTargetRelease) return;

        throw new NotSupportedException(
            $"The assembly targets {target} but this compiler protects assemblies for .NET {LeastTargetRelease} or "
            + "later. An artifact for an earlier target would abort at its first fault.");
    }

    // The method a frame refers to is never the one the program was written with. Virtualized methods run in engine
    // routines and kept methods ship under drawn names.
    private static void RefuseFrameMethodReads(ModuleDefinition module)
    {
        foreach (var method in module.GetAllTypes().SelectMany(type => type.Methods))
            if (method.CilMethodBody?.Instructions.Any(ReadsFrameMethod) == true)
                throw new NotSupportedException(
                    $"'{method.FullName}' reads the method a stack frame runs. No frame in a protected program names "
                    + "the written method because methods run as engine routines or ship under drawn names.");
    }

    private static bool ReadsFrameMethod(CilInstruction instruction)
    {
        return instruction.Operand is IMethodDescriptor { DeclaringType: { } owner } callee
               && ((owner.IsTypeOf("System.Diagnostics", "StackFrame") && callee.Name == "GetMethod")
                   || (owner.IsTypeOf("System.Diagnostics", "DiagnosticMethodInfo") && callee.Name == "Create"));
    }

    internal ProtectedProgram Compile(ModuleDefinition module)
    {
        // The stub entry of a library never runs but the layout still has an entry at address zero.
        _isLibrary = module.ManagedEntryPointMethod is null;

        // Read before this compile writes a method of its own.
        _unselectedMethods = new HashSet<MethodDefinition>(
            module.GetAllTypes().SelectMany(type => type.Methods)
                .Where(method => method.CilMethodBody is not null
                                 && _options.SelectedMethods is { } selected
                                 && !selected.Contains(method)),
            ReferenceEqualityComparer.Instance);

        var own = new HashSet<MethodDefinition>(
            module.GetAllTypes().SelectMany(type => type.Methods), ReferenceEqualityComparer.Instance);

        // Everything after this reads the program these produce.
        var written = new RewriteContext(module, _options, _isLibrary, _unselectedMethods);
        MachineRecord.Mark(module);
        InputPipeline.Run(InputPipeline.Early(), written);
        _strings = written.Strings;
        _earlyShims = [.. written.Shims.Added.Keys];

        // Read before the silent entry is added and before anything is normalised to see the program as its author
        // wrote it.
        _concurrent = _options.LowerLevelConcurrent ?? ConcurrentEntry.Find(module);

        // The host can call a delegate stored in an object from inside any host call that receives the object.
        if (TargetEngine.HasObjectHolders(_options) && HostDelegatesRewrite.HasSites(module))
            _concurrent =
            [
                .. _concurrent,
                "the module stores a delegate of its own as an object and the framework may call back into it from "
                + "inside an entry already running"
            ];

        _entryMethod = module.ManagedEntryPointMethod ?? EntryTrampolineRewrite.AddSilentEntry(module);

        Refuse(_isLibrary, _entryMethod);

        InjectAntiDebug(module, _entryMethod, _isLibrary);

        _wrappers = RewriteInput(module, _isLibrary);
        CrossedTargets.RaiseNamed(module);

        // A generic method's delegate type is known only after specialization. The delegates passed to the framework
        // are read again from the rewritten program.
        if (_options.LowerLevelConcurrent is null)
            _concurrent = [.. _concurrent, .. ConcurrentEntry.CallbackReasons(module).Except(_concurrent)];

        // The rewrite clones generic classes. The framework may call back into or return a clone where it would not for
        // the original instantiation.
        if (_options.LowerLevelConcurrent is null)
            _concurrent = [.. _concurrent, .. ConcurrentEntry.FrameworkReentryReasons(module).Except(_concurrent)];

        // The rewrite decides which held classes the host queries for their class.
        if (_options.LowerLevelConcurrent is null)
            _concurrent = [.. _concurrent, .. ConcurrentEntry.HeldClassReasons(_values).Except(_concurrent)];

        // Computed before anything is lifted because a wrapper's trampoline has to be in the module the compile reads.
        _preservedMethods = LibraryEntries.ResolvePreserved(module, _isLibrary, _options.PreservedMethods);

        // Only wrappable methods can be placed because a level is reached through a wrapper.
        _assignment = DepthAssignment.Resolve(
            module,
            _options.MethodDepths, _isLibrary ? null : _entryMethod, _options.SelectedMethods,
            _options.Depth, TargetEngine.EntersMethodsAtLevel(_options));

        _placedMethods = new HashSet<MethodDefinition>(
            _assignment.Levels.Keys, ReferenceEqualityComparer.Instance);

        _copies = CopyProgram(module, own);

        // Opaque branches are added before anything reads a body to make hardened methods lift like any other. The
        // depth assignment comes first because level cost decides which methods qualify.
        _hardenedMethods = HardenBeforeLifting(module, _placedMethods);

        // A CLR body is needed only for CLR callers and traceable builds where the wrapper appears in stack traces.
        _keepsABody = new HashSet<MethodDefinition>(
            LibraryEntries.WrapperCandidates(module, _preservedMethods, _options.SelectedMethods),
            ReferenceEqualityComparer.Instance);
        if (_options.NameStyle == InjectedNameStyle.Traceable) _keepsABody.UnionWith(_placedMethods);
        _keepsABody.UnionWith(HostEntries(_values));

        _wrappedMethods = new List<MethodDefinition>(_keepsABody);
        foreach (var one in _placedMethods)
            if (!_keepsABody.Contains(one))
                _wrappedMethods.Add(one);

        // A member of a held class that no entry can carry still fills its slot or the class would not load. The engine
        // runs its body and the CLR body refuses the host.
        var wrapped = new HashSet<MethodDefinition>(_wrappedMethods, ReferenceEqualityComparer.Instance);
        _unsupported = [.. UnsupportedSlots(_values).Where(slot => !wrapped.Contains(slot))];
        _keepsABody.UnionWith(_unsupported);

        _resumptions = StateMachineResumption.AddTo(module, _wrappedMethods);

        InputPipeline.Run(InputPipeline.Handlers(), _rewriting);

        _exports = [.. _options.ExportedMethods, .. _wrappedMethods];
        _trampolines = [.. EntryTrampolineRewrite.Apply(module, _exports, 0, _values.GetOrdinal)];

        // Methods this compile wrote such as trampolines are always selected because the caller's set cannot name them.
        var closed = Close(
            Close(
                Close(
                    _options.SelectedMethods,
                    [.. SynthesizedRoutines(module), .. AntiDebugReaders(), .. _paths?.Added ?? []]),
                [_entryMethod, .. _resumptions.Values.SelectMany(roles => roles).OfType<MethodDefinition>()]),
            _trampolines);
        _selection = Close(closed, StringRunRoutines(module, closed));

        // An emitted engine needs the entry to copy host arguments before the engine reads the module.
        if (TargetEngine.Emits(_options) && !_isLibrary && !_options.ReadsLevelOutput
            && StartedWithArguments(_entryMethod))
            HostArgumentsRewrite.Apply(_entryMethod);

        // The engine is chosen before the first lift because the probe below depends on its geometry.
        _engine = TargetEngine.For(_options, module, _concurrent.Count > 0, _values);

        _refusedMethods = GetGuardRefusals(module);

        // If the CFG backend rejects a guarded .cctor that the probe passed, every initializer is refused.
        (_core, _settledLayout) =
            ResolveStaticHomes(module, _entryMethod, _refusedMethods, _trampolines, _selection, _placedMethods);

        // Recurring runs are counted on a compiled program. Both compiles reserve the fusion positions and the choice
        // stays the same. The second compile is not counted because that would need a fixpoint.
        if (FusionFor(_core) is { } fused)
        {
            // If nothing recurs no position is reserved and the set is chosen at the full width of its table.
            _options = _options with { FusionPlan = fused.IsEmpty ? FusionPlan.None : fused };
            (_core, _settledLayout) =
                ResolveStaticHomes(module, _entryMethod, _refusedMethods, _trampolines, _selection, _placedMethods);
        }

        ReadWrappers(module);

        return WriteProtectedProgram(module);
    }

    private TypeDefinition? AntiDebugHolderOf(ModuleDefinition module)
    {
        return _options.AntiDebugHolder is { } name
            ? module.TopLevelTypes.FirstOrDefault(type => type.Namespace is null && type.Name == name)
            : null;
    }

    private FieldDefinition? Pair(ModuleDefinition module, IReadOnlySet<TypeDefinition> beforeStub)
    {
        if (_options.AntiDebug == AntiDebugLevel.Off || _options.FeedsNextLevel || AntiDebugHolderOf(module) is not { } holder)
            return null;

        var engine = module.TopLevelTypes.Where(type => !beforeStub.Contains(type)).ToList();
        var table = AntiDebugInjection.TableOf(holder);
        var traceable = _options.NameStyle == InjectedNameStyle.Traceable;
        var placed = AntiDebugPlacement.Place(module, holder, engine, _options.Keys, traceable, _options.NameStyle);
        AntiDebugPairs.Fill(module, placed, engine, _options.AntiDebug, _options.Keys, traceable, _options.NameStyle);

        return table;
    }

    private static IReadOnlyList<string> PatternStatement(EngineApis? engine)
    {
        if (engine is null || engine.Drive.Patterns.Count == 0) return [];

        var lengths = engine.Drive.Patterns.GroupBy(length => length).OrderBy(group => group.Key)
            .Select(group => $"{group.Count()} of {group.Key}");

        return
        [
            $"{KnobMeaning.PatternsLearned}{engine.Drive.Patterns.Count} registered as kinds ({string.Join(", ", lengths)} "
            + $"operations), running {engine.Drive.PatternsCover} operations of the executed programs, passing "
            + $"{engine.Drive.PatternsPassed} values between steps and leaving {engine.Drive.PatternsDropped} stores out"
        ];
    }

    private static IReadOnlyList<string> StackStatement(EngineApis? engine)
    {
        if (engine is null || engine.Drive.Pushed + engine.Drive.AtDepth == 0) return [];

        return
        [
            $"operand stack: {engine.Drive.Pushed} temporaries pushed where they are made and popped where they are "
            + $"used ({engine.Drive.Copied} of them copied by a dup, {engine.Drive.Swapped} swapped with the entry below), "
            + $"{engine.Drive.AtDepth} left at a depth in the frame"
        ];
    }

    private static IReadOnlyList<string> StoreSiteStatement(EngineApis? engine)
    {
        if (engine is null) return [];

        var drive = engine.Drive;
        if (drive.SitesRead + drive.WriteSiteCount + drive.SitesHosted == 0) return [];

        var callers = drive.HostedBy.Count == 0 ? "none" : string.Join(", ", drive.HostedBy);

        return
        [
            $"store sites: {drive.SitesRead} read and {drive.WriteSiteCount} written. Each relates its value where it "
            + $"is. Another {drive.SitesHosted} name no storage at build time and reach the routines relating over the "
            + $"router. Callers that reach a location through those routines: {callers}"
        ];
    }

    private static IReadOnlyList<string> KeyWordStatement(EngineApis? engine)
    {
        if (engine is null) return [];

        var edges = engine.KeyEdges + engine.CorrelatedEdges + engine.InvariantEdges + engine.IdentityEdges;
        if (engine.KeyWordReads == 0 && edges == 0) return [];

        var plain = engine.Drive.PathPlain.Values.Sum();
        var reasons = string.Join(
            ", ",
            engine.Drive.PathPlain
                .OrderBy(one => one.Key, StringComparer.Ordinal)
                .Select(one => $"{one.Value} {one.Key}"));

        return
        [
            $"path decode: {engine.Drive.PathDependent} blocks path dependent and {plain} plain"
            + (plain == 0 ? "" : $" ({reasons})"),
            $"key values: {engine.KeyWordReads} reads of a value derived from the recovered seed, "
            + $"{engine.KeyWordMoveCount} points of the walk write a pair of values again, {engine.KeyConstants} "
            + $"numbers stored as the remainder against a value and {engine.PlainConstants} as a pair of literals. No "
            + "opaque predicate or hidden constant the build wrote reads a local nothing writes",
            $"runs: {engine.MaskedRuns} copied masked by a keystream from key values, {engine.PlainRuns.Values.Sum()} "
            + "copied as they are"
            + (engine.PlainRuns.Count == 0
                ? ""
                : $" ({string.Join(", ", engine.PlainRuns.OrderBy(one => one.Key, StringComparer.Ordinal).Select(one => $"{one.Value} {one.Key}"))})"),
            $"predicates: {edges} edges, {engine.KeyEdges} behind a key word, {engine.CorrelatedEdges} behind "
            + $"a correlated pair, {engine.InvariantEdges} behind an invariant and {engine.IdentityEdges} behind an identity"
        ];
    }

    private void DecideHeap(CompiledCore core, StaticLayout settled, bool isLibrary, bool isolates)
    {
        var memory = RequireEngine().GeometryOf(settled, null).ConstantClassOrigin;
        var holds = core.Constants.Limit(memory) - settled.HeapBase;
        var demand = HeapDemand.Of(
            core.Meaning.Programs,
            isLibrary ? null : HostEntryPosition.At,
            settled.Memory.HeapCursorCell,
            holds);

        // A second writer runs methods the lift did not express and the demand never saw their allocations. Such a
        // build collects. A level build collects too because its heap is a band or borrowed cells.
        var unread = RequireEngine().Emits ? 0 : core.Meaning.Refused;

        var shortfall = Math.Max(0, -holds);
        var forgets = isolates && ManagedHeap.HasHostObjects(core.Meaning.Programs);
        if (demand.Collects || unread > 0 || shortfall > 0 || forgets)
            _engine = RequireEngine().Collecting(demand.UsedPositions + _options.WrittenBelow + shortfall);
    }

    // Wrappers and slots that no entry carries had their bodies replaced and do not ship the body the engine runs.
    private static void RefuseRetainedVirtualBody(
        IEnumerable<MethodDefinition> virtualized,
        IReadOnlyCollection<MethodDefinition> replaced,
        IReadOnlyList<string> accepted,
        IReadOnlyDictionary<MethodDefinition, string> reasons,
        IReadOnlyDictionary<FieldDefinition, ContestedStatic> contested,
        IReadOnlyDictionary<MethodDefinition, MethodDefinition> unrun)
    {
        var acceptedNames = new HashSet<string>(accepted, StringComparer.Ordinal);
        List<string> kept = [];
        foreach (var method in virtualized)
            if (method.DeclaringType is { } declaring && method.CilMethodBody is not null
                && !replaced.Contains(method) && !RuntimeSource.IsCloned(declaring)
                && !acceptedNames.Contains(method.FullName))
                kept.Add($"{method.FullName}{Environment.NewLine}    {HostNote(method, reasons, contested)}");

        if (kept.Count == 0) return;

        throw new NotSupportedException(
            $"{kept.Count} methods this build runs inside the engine are still reached as CLR code by something it "
            + "keeps. Their bodies would ship readable beside the engine's copy. To accept that, name each under "
            + "accept-readable in the [selection] table of your document:"
            + string.Concat(kept.Select(name => $"{Environment.NewLine}  {name}")) + InitializersNotRun(unrun));
    }

    // A callback entry reads the host's word as one of the engine's objects. A callback kept as CLR code would read a
    // number as an object.
    private static void RejectFallenCallback(
        IReadOnlyList<MethodDefinition> kept,
        IReadOnlyDictionary<MethodDefinition, string> reasons,
        HostObjectTypes held)
    {
        foreach (var method in kept)
            if (held.Calling.Contains(method))
                throw new NotSupportedException(
                    $"'{method.FullName}' is how the host calls back a delegate this program made. Only the engine can "
                    + $"run it but the compile kept it as CLR code: {reasons.GetValueOrDefault(method)}");
    }

    private static void RejectHostObjectRead(
        IReadOnlyList<MethodDefinition> kept,
        IReadOnlyDictionary<MethodDefinition, string> reasons,
        HostObjectTypes held,
        string? guardsFell,
        IReadOnlyDictionary<FieldDefinition, ContestedStatic> contested,
        IReadOnlyDictionary<MethodDefinition, MethodDefinition> unrun)
    {
        if (held.Types.Count == 0) return;

        HashSet<TypeDefinition> faults = new(held.Faults, ReferenceEqualityComparer.Instance);
        HashSet<TypeDefinition> holders = new(
            held.Types.Where(type => !faults.Contains(type)), ReferenceEqualityComparer.Instance);
        List<string> naming = [];
        foreach (var method in kept)
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
            {
                if (instruction.OpCode.Code is not (CilCode.Ldfld or CilCode.Ldflda or CilCode.Stfld)
                    || instruction.Operand is not FieldDefinition { DeclaringType: { } owner } field
                    || !holders.Contains(owner))
                    continue;

                naming.Add(
                    $"{method.FullName} names {field.FullName} and was kept because "
                    + (reasons.GetValueOrDefault(method) ?? "of nothing it states")
                    + Contesting(method, contested));

                break;
            }
        }

        if (naming.Count == 0) return;

        throw new NotSupportedException(
            $"{naming.Count} methods kept as CLR code name a field of a class whose objects live in the engine's "
            + "memory. The CLR code would read a holder that contains none of the program's state:"
            + string.Concat(naming.Select(name => $"{Environment.NewLine}  {name}")) + InitializersNotRun(unrun)
            + (guardsFell is null
                ? string.Empty
                : $"{Environment.NewLine}The compile that runs the type initializers was refused first because: "
                    + $"{guardsFell}"));
    }

    private static void RejectUnopenableEntry(
        IReadOnlyList<MethodDefinition> wrappedMethods,
        IReadOnlySet<MethodDefinition> preserved,
        bool isolated,
        bool references,
        IReadOnlyDictionary<MethodDefinition, string> kept,
        IReadOnlyDictionary<FieldDefinition, ContestedStatic> contested,
        IReadOnlyDictionary<MethodDefinition, MethodDefinition> unrun)
    {
        if (wrappedMethods.Count == 0) return;

        foreach (var entry in wrappedMethods)
        {
            if (!preserved.Contains(entry) && !isolated)
                throw new NotSupportedException(
                    $"'{entry.FullName}' is reached from inside this module. Entering the engine this build emits "
                    + "resets every value a form stores and would discard the records the run had reached. Name it as "
                    + "part of the published surface or use the written runtime with the bench engine. "
                    + HostNote(entry, kept, contested) + InitializersNotRun(unrun));

            if (!EngineWrapper.CanWrap(entry, references))
                throw new NotSupportedException(
                    $"'{entry.FullName}' is an entry this module publishes but the engine this build emits cannot be "
                    + "entered at it because its signature contains a type that no value fits. Publish a surface of "
                    + "64-bit values or use the written runtime with the bench engine.");
        }
    }

    private static string HostNote(
        MethodDefinition entry,
        IReadOnlyDictionary<MethodDefinition, string> kept,
        IReadOnlyDictionary<FieldDefinition, ContestedStatic> contested)
    {
        List<string> reaching = [];
        foreach (var (method, reason) in kept)
            if (Names(method, entry))
                reaching.Add($"'{method.FullName}' kept because {reason}{Contesting(method, contested)}");

        return reaching.Count == 0
            ? "The eraser keeps it for the host to reach directly because no method kept as CLR code names it."
            : $"It is reached from {string.Join("; and from ", reaching)}.";
    }

    // A default member of the program's interface stays declared to let implementing classes load. One that implements
    // another interface's member can be called through that member.
    private static IEnumerable<MethodDefinition> UncalledDefaults(
        ModuleDefinition module, IReadOnlyList<MethodDefinition> virtualized)
    {
        var engine = new HashSet<MethodDefinition>(virtualized, ReferenceEqualityComparer.Instance);
        List<MethodDefinition> clr =
        [
            .. module.GetAllTypes().SelectMany(type => type.Methods)
                .Where(method => method.CilMethodBody is not null && !engine.Contains(method))
        ];

        return virtualized.Where(member =>
            member is { IsVirtual: true, IsAbstract: false, CilMethodBody: not null, DeclaringType.IsInterface: true }
            && !member.DeclaringType.MethodImplementations.Any(implemented => implemented.Body == member)
            && !clr.Any(caller => Names(caller, member)));
    }

    private static bool Names(MethodDefinition caller, MethodDefinition target)
    {
        return caller.CilMethodBody is { } body
               && body.Instructions.Any(instruction =>
                   ReferenceEquals(OwnDefinitions.FindMethod(instruction.Operand), target));
    }

    private static string Contesting(
        MethodDefinition method,
        IReadOnlyDictionary<FieldDefinition, ContestedStatic> contested,
        HashSet<FieldDefinition>? followed = null)
    {
        if (method.CilMethodBody is not { } body) return string.Empty;

        followed ??= new HashSet<FieldDefinition>(ReferenceEqualityComparer.Instance);
        List<string> named = [];
        foreach (var field in body.Instructions.Select(one => one.Operand).OfType<FieldDefinition>().Distinct())
        {
            if (!contested.TryGetValue(field, out var first) || !followed.Add(field)) continue;

            var further = first.Method is { } contester ? Contesting(contester, contested, followed) : string.Empty;
            named.Add(
                $"'{field.FullName}' was first contested by '{first.Method?.FullName}' that was kept because "
                + $"{first.Reason}{further}");
        }

        return named.Count == 0 ? string.Empty : $" ({string.Join("; ", named)})";
    }

    private static string InitializersNotRun(IReadOnlyDictionary<MethodDefinition, MethodDefinition> unrun)
    {
        return unrun.Count == 0
            ? string.Empty
            : " Initializers not run before the entry: "
              + string.Join("; ", unrun.Select(pair => $"'{pair.Key.FullName}' reaching '{pair.Value.FullName}'"))
              + ".";
    }

    // The members of held classes that fill a slot and that no entry can carry because an argument is an array of
    // arrays.
    private static IEnumerable<MethodDefinition> UnsupportedSlots(HostObjectTypes held)
    {
        if (held.GetOrdinal is null) yield break;

        foreach (var type in held.Types)
        foreach (var method in type.Methods)
            if (method is { IsVirtual: true, IsAbstract: false, CilMethodBody: not null }
                && !EngineWrapper.CanBeEntry(method, held))
                yield return method;
    }

    private static CilMethodBody Refusing(IMethodDescriptor refusal)
    {
        var body = new CilMethodBody();
        body.Instructions.Add(CilOpCodes.Newobj, refusal);
        body.Instructions.Add(CilOpCodes.Throw);

        return body;
    }

    private static IEnumerable<MethodDefinition> HostEntries(HostObjectTypes held)
    {
        if (held.FindClass is { } kind) yield return kind;

        foreach (var calls in held.Calling) yield return calls;

        foreach (var type in held.Types)
        foreach (var method in type.Methods)
            if (method is { IsVirtual: true, IsAbstract: false, CilMethodBody: not null }
                && EngineWrapper.CanBeEntry(method, held))
                yield return method;
    }

    private void Refuse(bool isLibrary, MethodDefinition entryMethod)
    {
        if (BuildBounds.GetRangeError(_options) is { } outside) throw new NotSupportedException(outside);

        foreach (var engine in _options.Envelope.FixedAt.Keys)
            if (engine > _options.DeepestLevel)
                throw new NotSupportedException(
                    $"This build fixes forms at engine {engine} but it has only engines 0 to {_options.DeepestLevel}. "
                    + "Engine 0 runs the program.");

        if (_options.EnableProtection && _options.HasExplicitSeed)
            throw new InvalidOperationException(
                "A protected build cannot take an explicit seed because it derives its seed from its mark. Set "
                + "CompileOptions.Keys instead.");

        // Only an entry the module declared is checked. A library's is synthesized just now and no selection could name
        // it.
        if (!isLibrary && _options.SelectedMethods is { } requested && !requested.Contains(entryMethod))
            throw new InvalidOperationException(
                $"'{entryMethod.FullName}' is the module's entry point and cannot be left out of the selection. An "
                + "unselected entry would leave the artifact with two entry points.");

        if (_options.Depth > 0 && _options.MethodDepths.Values.Any(level => level > _options.Depth))
            throw new NotSupportedException(
                "A program at depth cannot also place a method deeper. Placing methods at two levels is supported.");

        if (_options.DeepestLevel > BuildBounds.DeepestLevel)
            throw new NotSupportedException(
                "A build may request at most two levels by depth or by placement. A deeper stack has one interpreter "
                + "for every level below the outermost and the levels between would read each other's operations.");
    }

    private IReadOnlyList<int> GuardedRegions(Compiler compiler, CompiledMethod compiled)
    {
        if (_options.Secret is null && _options.SecretGuard is null && _options.SecretUnlock is null)
            return [];

        if (_options.Secret is null || _options.SecretGuard is null || _options.SecretUnlock is null)
            throw new NotSupportedException(
                "A secret, the method it guards and the method that derives it must be set together. This build set "
                + "only some of them.");

        if (!_options.EnableProtection)
            throw new NotSupportedException(
                "A secret cannot be used in an unprotected build because that build encrypts nothing.");

        if (_options.SecretRounds < 1)
            throw new NotSupportedException(
                $"A derivation needs at least one round but this build requests {_options.SecretRounds}.");

        var guarded = new SortedSet<int>();
        foreach (var named in GuardNames())
        {
            foreach (var region in RegionsOf(compiler, compiled, named)) guarded.Add(region);
        }

        return [.. guarded];
    }

    private IReadOnlyList<int> GuardedPrograms(Compiler compiler, IReadOnlyList<int> regions)
    {
        if (regions.Count == 0) return [];

        List<int> programs = [];
        foreach (var named in GuardNames())
        foreach (var (method, position) in compiler.MethodProgramPositions)
        {
            if (method.FullName != named) continue;

            programs.Add(position);

            break;
        }

        return programs;
    }

    private IReadOnlyList<string> GuardNames()
    {
        var names = _options.SecretGuards;

        if (names.Count == 0)
            throw new NotSupportedException(
                "A secret guards methods this build names but this build named none.");

        if (names.Distinct(StringComparer.Ordinal).Count() != names.Count)
            throw new NotSupportedException(
                $"'{_options.SecretGuard}' names the same guarded method more than once. A region can only be "
                + "encrypted once.");

        return names;
    }

    private static IReadOnlyList<int> RegionsOf(Compiler compiler, CompiledMethod compiled, string named)
    {
        var guard = compiler.MethodBlobAddresses.Keys
                        .FirstOrDefault(method => method.FullName == named)
                    ?? throw new NotSupportedException(
                        $"'{named}' is named as a method a secret guards but this compile did not virtualize a method "
                        + "of that name.");

        var start = compiler.MethodBlobAddresses[guard];
        var end = compiler.MethodBlobAddresses.Values.Where(address => address > start)
            .DefaultIfEmpty(compiled.Code.Length)
            .Min();

        var regions = new List<int>();
        for (var region = 0; region < compiled.BlockStarts.Count; region++)
        {
            if (compiled.BlockStarts[region] >= start && compiled.BlockStarts[region] < end)
                regions.Add(region);
        }

        if (regions.Count == 0)
            throw new NotSupportedException(
                $"'{named}' landed in the blob without a region of its own and there is nothing for a secret to "
                + "guard.");

        return regions;
    }

    private static bool StartedWithArguments(MethodDefinition entryMethod)
    {
        var parameters = entryMethod.Signature?.ParameterTypes;

        return parameters is { Count: 1 }
               && parameters[0] is SzArrayTypeSignature { BaseType: { } element }
               && element.IsTypeOf("System", "String");
    }

    private (CompiledCore Core, StaticLayout Settled) CompileWithGuards(
        ModuleDefinition module, MethodDefinition entryMethod, IReadOnlySet<MethodDefinition>? refused,
        IReadOnlyList<MethodDefinition> trampolines, IReadOnlySet<MethodDefinition>? selection,
        IReadOnlySet<MethodDefinition> placed, IReadOnlyDictionary<FieldDefinition, ContestedStatic>? contested)
    {
        // This takes two builds. The first picks guarded types before instrumentation to stop a guard site from
        // bootstrapping a new one. The second also lays out the guard fields that CompileCore needs.
        var pre = StaticLayout.Build(module, refused, contested, _options.Memory);
        var restore = StaticInitializerGuards.Instrument(module, pre.GuardedInitializers, _guards);
        try
        {
            // This compile added the guard fields and they get a cell whatever the module's own initializers do.
            var statics = StaticLayout.Build(module, refused, contested, OwnedFields(restore), _options.Memory);
            var core = CompileCore(module, entryMethod, statics, trampolines, restore.AddedHelpers, placed,
                Close(selection, restore.AddedHelpers));

            // The synthetic run helpers are dropped from the partitions. A virtualized helper is already in the blob
            // and a fallen back one is dead because GuardRestore removed its callers.
            var helpers = new HashSet<MethodDefinition>(restore.AddedHelpers, ReferenceEqualityComparer.Instance);
            core = core with
            {
                VirtualizedMethods = [.. core.VirtualizedMethods.Where(m => !helpers.Contains(m))],
                FallbackMethods = [.. core.FallbackMethods.Where(m => !helpers.Contains(m))]
            };
            return (core, statics);
        }
        catch (NotSupportedException guarded)
        {
            // A guarded .cctor or callee passed the probe but failed in codegen.
            restore.Restore();
            _guardsFell = RootCause(guarded);
            var without = StaticLayout.Build(module, GetInitializers(module), contested, _options.Memory);
            var none = StaticInitializerGuards.Instrument(module, without.GuardedInitializers, _guards);
            try
            {
                var ownedWithout = StaticLayout.Build(
                    module, GetInitializers(module), contested, OwnedFields(none), _options.Memory);
                return (CompileCore(module, entryMethod, ownedWithout, trampolines, none.AddedHelpers, placed,
                    Close(selection, none.AddedHelpers)), ownedWithout);
            }
            catch (NotSupportedException withoutGuards)
            {
                throw new NotSupportedException(
                    $"The program could not be compiled with its lazy initializer guards ({RootCause(guarded)}) and "
                    + $"could not be compiled without them either ({withoutGuards.Message}).",
                    withoutGuards);
            }
            finally
            {
                none.Restore();
            }
        }
        // Restore may run both in the catch and here. A second restore changes nothing.
        finally
        {
            restore.Restore();
        }
    }

    // Runs before every other rewrite to compile the readers like the program's own methods.
    private void InjectAntiDebug(ModuleDefinition module, MethodDefinition entryMethod, bool isLibrary)
    {
        if (_options.AntiDebugKeyed is not null && _options.AntiDebug == AntiDebugLevel.Off)
            throw new NotSupportedException(
                $"'{_options.AntiDebugKeyed}' is named as the keyed method but anti-debug is off. A keyed method "
                + "chooses by what anti-debug reads. Turn anti-debug on.");

        // Runs before every other rewrite to compile the readers like the program's own methods and to read each
        // literal as written.
        if (_options.AntiDebug != AntiDebugLevel.Off && !_options.ReadsLevelOutput
            && (_options.AntiDebugKeyed is not null
                || AntiDebugInjection.HasNumbers(module, entryMethod, _options.SelectedMethods, isLibrary)))
        {
            _antiDebug = AntiDebugInjection.Apply(
                module, _options.Keys, _options.AntiDebug, _options.AntiDebugReaders, entryMethod, _options.SelectedMethods,
                isLibrary, _options.AntiDebugKeyed, _options.ProgramChanges.HasFlag(ProgramChanges.Traps));
            _options = _options with { AntiDebugHolder = _antiDebug.Host.Name?.Value };
        }

        if (AntiDebugHolderOf(module) is { } antiDebugHolder)
        {
            _antiDebugRetained = new HashSet<MethodDefinition>(
                new[] { antiDebugHolder }.SelfAndNested().SelectMany(type => type.Methods).Where(method => method.CilMethodBody is not null),
                ReferenceEqualityComparer.Instance);
            _options = _options with
            {
                NativeMethods = new HashSet<MethodDefinition>(
                    _options.NativeMethods.Concat(_antiDebugRetained), ReferenceEqualityComparer.Instance)
            };
        }
    }

    private ProgramChanges FindProgramChanges()
    {
        if (!_options.EnableProtection) return ProgramChanges.None;

        var changes = ProgramChanges.None;
        foreach (var (protection, _) in ProtectionOrder.Of(ProtectionRegistry.Describe(), _options.Protections))
            changes |= protection.Name switch
            {
                ProtectionRegistry.Loops => ProgramChanges.Loops,
                ProtectionRegistry.Paths => ProgramChanges.Paths,
                ProtectionRegistry.Traps => ProgramChanges.Traps,
                _ => ProgramChanges.None
            };

        return changes;
    }

    // Comes after the rewrites because they reason about where a local gets its value.
    private CodeCopies CopyProgram(ModuleDefinition module, IReadOnlySet<MethodDefinition> own)
    {
        if (_options.ReadsLevelOutput) return default;

        var copiesLoops = _options.ProgramChanges.HasFlag(ProgramChanges.Loops);
        if (_options.ProgramChanges.HasFlag(ProgramChanges.Paths)) _paths = new PathChooser(module, _options.Keys);
        if (!copiesLoops && _paths is null) return default;

        // Only the engine can run what is added here.
        HashSet<MethodDefinition> left = new(
            [
                .. _placedMethods, .. _rewriting.Crossing(), .. _earlyShims, .. SynthesizedRoutines(module)
            ],
            ReferenceEqualityComparer.Instance);
        var bodies = module.GetAllTypes().SelectMany(type => type.Methods)
            .Where(method => method.CilMethodBody is { Instructions.Count: > 0 } && !left.Contains(method)
                             && method.GenericParameters.Count == 0
                             && method.DeclaringType!.GenericParameters.Count == 0
                             && !BlockLowerer.IsSimpleLeafShape(method, out _))
            .ToArray();

        return ProgramCopier.Apply(
            _options.Keys, bodies, own, _isLibrary ? null : _entryMethod, copiesLoops, _paths);
    }

    private IReadOnlyCollection<MethodDefinition> HardenBeforeLifting(
        ModuleDefinition module, IReadOnlySet<MethodDefinition> placed)
    {
        HashSet<MethodDefinition> hardenedSet = new(ReferenceEqualityComparer.Instance);
        foreach (var (protection, times) in
                 ProtectionOrder.Of(ProtectionRegistry.Describe(), _options.Protections))
        {
            if (protection.Phase != ProtectionPhase.Program || protection.Name != "branch") continue;

            for (var time = 0; time < times; time++)
                hardenedSet.UnionWith(
                    ProgramBranchHardening.Apply(
                        module, _options.Keys, _options.Depth, placed, TargetEngine.DrawsIdentities(_options),
                        _options.IdentityPredicates));
        }

        return hardenedSet;
    }

    // Methods the engine runs that kept CLR code still calls get entries. They are known only after compiling and the
    // build may compile again a few times.
    private void ReadWrappers(ModuleDefinition module)
    {
        if (_options.ReachesALevel) return;

        // The eraser keeps no entry for a resumption because its type leaves the module first. The resumptions and
        // their types do not change while the entries are read and are computed once.
        var entered = new HashSet<MethodDefinition>(
            _resumptions.Values.SelectMany(roles => roles).OfType<MethodDefinition>(),
            ReferenceEqualityComparer.Instance);
        List<TypeDefinition> detached =
            [.. entered.Select(role => role.DeclaringType).OfType<TypeDefinition>().Distinct()];
        var wrapperSet = new HashSet<MethodDefinition>(_wrappedMethods, ReferenceEqualityComparer.Instance);

        // The set of entries only grows and the loop therefore terminates.
        while (true)
        {
            var entries = new HashSet<MethodDefinition>(
                _wrappedMethods.Where(one => !entered.Contains(one)), ReferenceEqualityComparer.Instance);

            var frontier = KeepCalls.Of(
                module, _core.VirtualizedMethods, _core.FallbackMethods, entries, _values.Types, detached);

            // A kept body refers to the instance wrapper in front of a static delegate target until the target is
            // restored. The entry is the static method the wrapper represents.
            List<MethodDefinition> reached = [];
            foreach (var method in frontier)
            {
                var entry = _wrappers.TryGetValue(method, out var target) && target is MethodDefinition own
                                                                      && !wrapperSet.Contains(own)
                    ? own
                    : method;

                if (wrapperSet.Add(entry) && EngineWrapper.CanBeEntry(entry, _values)) reached.Add(entry);
            }

            if (reached.Count == 0) return;

            var added = EntryTrampolineRewrite.Apply(module, reached, _exports.Count, _values.GetOrdinal);
            _exports.AddRange(reached);
            _wrappedMethods.AddRange(reached);
            _keepsABody.UnionWith(reached);
            _trampolines.AddRange(added);
            _selection = Close(_selection, added);

            (_core, _settledLayout) =
                ResolveStaticHomes(module, _entryMethod, _refusedMethods, _trampolines, _selection, _placedMethods);
        }
    }

    private ProtectedProgram WriteProtectedProgram(ModuleDefinition module)
    {
        // The heap was decided over the programs the static compile lifted. A build that cannot prove its allocations
        // fit compiles again with every program on the collected heap.
        DecideHeap(_core, _settledLayout, _isLibrary, _concurrent.Count > 0);
        if (RequireEngine().Accepts.CollectsHeap)
        {
            (_core, _settledLayout) =
                ResolveStaticHomes(module, _entryMethod, _refusedMethods, _trampolines, _selection, _placedMethods);
            ReadWrappers(module);
        }

        // A method that got a wrapper and then fell back drops the wrapper. Its trampoline would otherwise recurse
        // until the stack ends. Its reserved address goes unused.
        _fellBack = new HashSet<MethodDefinition>(_core.FallbackMethods, ReferenceEqualityComparer.Instance);
        _wrapperAddresses = new Dictionary<MethodDefinition, int>(ReferenceEqualityComparer.Instance);

        // An emitted engine is entered by the program's published entry and not the address.
        _wrapperPrograms = new Dictionary<MethodDefinition, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < _wrappedMethods.Count; i++)
        {
            var laid = _core.EntryAddresses[_options.ExportedMethods.Count + i];
            if (_fellBack.Contains(_wrappedMethods[i]) || laid < 0) continue;

            _wrapperAddresses[_wrappedMethods[i]] = laid;
            if (_core.ProgramPositions.TryGetValue(
                    _trampolines[_options.ExportedMethods.Count + i], out var position))
                _wrapperPrograms[_wrappedMethods[i]] = position;
        }

        _resumptionAddresses = StateMachineResumption.Detach(module, _resumptions, _wrapperAddresses);
        _wrappedMethods = [.. _wrappedMethods.Where(m => !_fellBack.Contains(m) && _wrapperAddresses.ContainsKey(m))];

        // A resumption is reached only by address. One that lost its address above also loses its engine entry because
        // nobody would open it.
        foreach (var detached in _wrapperPrograms.Keys.Where(one => !_wrapperAddresses.ContainsKey(one)).ToList())
            _wrapperPrograms.Remove(detached);

        // A method kept as ordinary IL has no blob address. It keeps its wrapper and loses its level. The compile's
        // reason is reported.
        _assignment = _assignment.Dropping(_core.FallbackReasons);

        // Must run before attribute erasure removes the attributes that say which state machine a method starts. The
        // machine needs its method's level to make its holder re-enter where the body lives.
        _machineLevels = StateMachinePlacement.Levels(_assignment.Levels, module);

        // Must run before erasure removes methods. Every method with a body is virtualized or falls back and one that
        // does neither can be named but not reached.
        _methodsWithCode =
        [
            .. module.GetAllTypes()
                .Where(t => !ToolchainTypes.IsToolchainOwn(t))
                .SelectMany(t => t.Methods)
                .Where(m => m.CilMethodBody is not null),
            .. ToolchainTypes.CalledHelpers(module)
        ];

        RejectFallenCallback(_core.FallbackMethods, _core.FallbackReasons, _values);

        // Entries the emitted engine cannot open are refused before the eraser reads the module.
        if (RequireEngine().Emits)
        {
            RejectHostObjectRead(
                _core.FallbackMethods, _core.FallbackReasons, _values, _guardsFell, _contestedBy, _unrun);
            RejectUnopenableEntry(
                _wrappedMethods,
                _preservedMethods,
                RequireEngine().Described.Set.Needs(Requirement.Isolation),
                _values.GetOrdinal is not null,
                _core.FallbackReasons,
                _contestedBy,
                _unrun);
        }

        // Wrapper bodies are removed before erasure because they would pin every private method they call.
        HostObjectsRewrite.Finish(module, _values);

        foreach (var wrapper in _wrappedMethods)
            wrapper.CilMethodBody = null;

        var refusal = module.DefaultImporter.ImportMethod(
            typeof(NotSupportedException).GetConstructor(Type.EmptyTypes)!);
        foreach (var slot in _unsupported)
            if (slot.DeclaringType is not null)
                slot.CilMethodBody = Refusing(refusal);

        List<MethodDefinition> uncalled = [.. UncalledDefaults(module, _core.VirtualizedMethods)];
        foreach (var member in uncalled)
            member.CilMethodBody = Refusing(refusal);

        // A method the lowering did not take runs on the CLR. The CLR refuses a delegate over an instance method with
        // no receiver. Those delegates get their static target back before anything reads the module again.
        StaticDelegateTargetRewrite.Restore(_wrappers, _core.FallbackMethods);

        // A level method with no CLR caller keeps no body. Keeping one would keep its type alive.
        HashSet<MethodDefinition> refused = new(ReferenceEqualityComparer.Instance);
        _fallbacks = MetadataEraser.Erase(module, _core.VirtualizedMethods, _core.FallbackMethods,
            _core.FallbackReasons,
            _keepsABody,
            _preservedMethods,
            _options.NameStyle == InjectedNameStyle.Traceable
                ? [.. _core.FallbackMethods.Select(one => one.Name?.ToString() ?? "kept")]
                : RuntimeRenamer.DrawEmittedNames(
                    _options.Keys, _core.FallbackMethods.Count, "_fallbacks", _options.NameStyle),
            HostObjectsRewrite.GetWrittenMembers(_values),
            refused);

        RefuseRetainedVirtualBody(
            _core.VirtualizedMethods, [.. _wrappedMethods, .. _unsupported, .. uncalled, .. refused],
            _options.AcceptedReadable,
            _core.FallbackReasons, _contestedBy, _unrun);

        // Site keys start past the compiled indices. Anti-debug services read native memory and get no untyped body.
        _fallbackSelection = RequireEngine().Accepts.WordBody
            ? UntypedFallbackWriter.Select(
                module,
                [.. _fallbacks.Select(fallback => fallback.Method).Where(method => !_antiDebugRetained.Contains(method))],
                _options, _methodsWithCode.Count, ElementsOf(module), _preservedMethods,
                _core.Externals)
            : UntypedFallbackSelection.None;

        // The engine measures the anti-debug service bodies. Shape and wrap them before the stub goes in.
        if (!_options.FeedsNextLevel && AntiDebugHolderOf(module) is { } services)
        {
            AntiDebugShaping.Shape(services, _options);
            BodyRegionWrap.Wrap(new[] { services }.SelfAndNested().SelectMany(type => type.Methods));
        }

        var holder = AntiDebugHolderOf(module);
        _names.Rename([.. module.GetAllTypes().Where(type => IsRenamed(type, holder))]);
        _names.RenameFamilies(module);

        _beforeStub = [.. module.TopLevelTypes];
        var (injectedNamespace, injectedRuntime) = InjectStub(module);

        UntypedFallbackWriter.Write(module, _fallbackSelection, _options, injectedRuntime);

        // This must run after erasure. A compile that feeds a level skips it because the compile above reads its bodies
        // again.
        if (!_options.FeedsNextLevel)
            RuntimeBranchHardener.HardenMethods(
                [.. _fallbacks.Select(fallback => fallback.Method).Where(method => !_hardenedMethods.Contains(method))],
                _options.Keys,
                RuntimeBranchHardener.Fallbacks,
                TargetEngine.DrawsIdentities(_options),
                _options.IdentityPredicates);

        // Pair after every pass that writes a body because each pair copies the body its original ships with.
        var table = Pair(module, _beforeStub);

        // Names and regions are written after pairing to treat both sides of a pair alike.
        if (!_options.FeedsNextLevel)
        {
            // This runs after pairing and before names are chosen to give the types it makes names too.
            ModuleSpread.Spread(
                module,
                [.. module.TopLevelTypes.Where(type => !_beforeStub.Contains(type))],
                injectedNamespace,
                _options.Keys,
                _options.NameStyle);

            LateNames.Draw(module, _options.Keys, _options.NameStyle, _preservedMethods);
            ModuleRegionWrap.Wrap(module, [.. module.TopLevelTypes.Where(type => !_beforeStub.Contains(type))]);
        }

        RuntimeInjector.RetargetCoreLibrary(module);

        var added = new HashSet<MethodDefinition>(
            _fallbacks.Select(fallback => fallback.Method)
                .Where(method => _hostRun.ContainsKey(method) || _antiDebugRetained.Contains(method)
                                 || IsBoundaryMethod(method)),
            ReferenceEqualityComparer.Instance);

        return new ProtectedProgram
        {
            AntiDebugHolder = _options.AntiDebugHolder,
            WantsAntiDebug = _options.AntiDebug != AntiDebugLevel.Off,
            AntiDebugInjected = _antiDebug,
            Copies = _copies,
            AntiDebugTable = table,
            InstructionSet = _options.BuiltSet() is { } chosen
                ? [.. chosen.Operations.Select(operation => operation.Name)]
                : [],
            Module = module,
            Bytecode = _core.Container.Write(Reading.Canonical),
            Container = _core.Container,
            MethodsVirtualized = _methodsWithCode.Count - _fallbacks.Count,
            SecretRegions = _core.SecretRegions,
            SecretStrength = _options.Secret is { } named ? SecretStrength.Of(named) : null,
            EntryProgram = _core.EntryProgram,
            Injection = _core.Plan,
            Externals = _core.Externals,
            Constants = _core.Constants,
            HeapBase = _settledLayout.HeapBase,
            InjectedNamespace = injectedNamespace,
            Engine = injectedRuntime.Engine,
            InjectedGuards = injectedRuntime.Guards,
            Fallbacks = _fallbacks,
            AddedMethods = added,
            HostShims = new HashSet<MethodDefinition>(
                added.Where(_hostRun.ContainsKey), ReferenceEqualityComparer.Instance),
            Held = _held,
            UnselectedMethods = new HashSet<MethodDefinition>(
                _fallbacks.Select(fallback => fallback.Method)
                    .Where(method => _selection is { } selected
                                     && !selected.Contains(method)
                                     && !added.Contains(method)),
                ReferenceEqualityComparer.Instance),
            TypeLayout = _core.TypeLayout,
            StaticCells = _settledLayout.TotalCells,
            FlagAdjacency = _core.FlagAdjacency,
            EntryAddresses = [.. _core.EntryAddresses.Take(_options.ExportedMethods.Count)],
            MethodDepths = _assignment.Levels,
            DepthRefusals = _assignment.RefusedMethods,
            ConcurrentEntry = _concurrent,
            PositionsWritten = _positionsWritten,
            Levels = _levels,
            EngineKnobs =
            [
                .. KnobMeaning.Statements(_options), .. PatternStatement(injectedRuntime.Engine),
                .. KeyWordStatement(injectedRuntime.Engine),
                .. StackStatement(injectedRuntime.Engine),
                .. StoreSiteStatement(injectedRuntime.Engine),
                .. injectedRuntime.Rewrites
            ]
        };
    }

    // Order matters: a pass may read only what the passes above it produced.
    private IReadOnlyDictionary<MethodDefinition, IMethodDefOrRef> RewriteInput(
        ModuleDefinition module, bool isLibrary)
    {
        HashSet<TypeDefinition> written = new(module.GetAllTypes(), ReferenceEqualityComparer.Instance);
        _rewriting = new RewriteContext(module, _options, isLibrary, _unselectedMethods);
        _names = _rewriting.Names;
        InputPipeline.Run(InputPipeline.Main(), _rewriting);
        _hostRun = _rewriting.Shims.Added;
        InputPipeline.Run(InputPipeline.Normalize(), _rewriting);
        _values = _rewriting.HeldTypes;
        _held = HeldClasses.Of(_values.Types, written);

        // A class the host holds is named to the host by its full name during lowering. Rename it before that.
        _names.Rename(_values.Types.Where(type => !_isLibrary || !IsPublished(type)));
        return _rewriting.DelegateWrappers;
    }

    private bool IsRenamed(TypeDefinition type, TypeDefinition? antiDebug)
    {
        var outermost = type;
        while (outermost.DeclaringType is { } declaring) outermost = declaring;

        return !ToolchainTypes.IsToolchainOwn(outermost)
               && !RuntimeSource.IsCloned(type)
               && outermost != antiDebug
               && !LateNames.IsWritten(outermost)
               && !(_isLibrary && IsPublished(type))
               && !type.Methods.Any(_preservedMethods.Contains)
               && type.DeclaringModule!.Resources.All(resource => resource.Name != $"{type.FullName}.resources");
    }

    private static bool IsPublished(TypeDefinition type)
    {
        for (var level = type; level is not null; level = level.DeclaringType)
            if (!(level.IsPublic || level.IsNestedPublic))
                return false;

        return true;
    }

    private FusionPlan? FusionFor(CompiledCore core)
    {
        if (!_options.DrawsSet || _options.FusionPlan is not null || _options.FusedPositions == 0)
            return null;

        var code = core.EntryProgram.Code;
        var regions = core.EntryProgram.BlockStarts;

        return FusionPlan.From(
            code, FusionPlan.Entered(code, regions), _options.FusionLimits, _options.FusedPositions);
    }

    private (CompiledCore Core, StaticLayout Settled) ResolveStaticHomes(
        ModuleDefinition module,
        MethodDefinition entryMethod,
        IReadOnlySet<MethodDefinition>? refused,
        IReadOnlyList<MethodDefinition> trampolines,
        IReadOnlySet<MethodDefinition>? selection,
        IReadOnlySet<MethodDefinition> placed)
    {
        while (true)
        {
            var attempt = CompileWithGuards(module, entryMethod, refused, trampolines, selection, placed, _contestedBy);
            foreach (var kept in attempt.Core.FallbackMethods) _paths?.Settle(kept);

            var keptFields = NamedStatics(attempt.Core.FallbackMethods);
            var virtualizedFields = NamedStatics(attempt.Core.VirtualizedMethods);
            var found = false;
            foreach (var field in keptFields)
                if (virtualizedFields.Contains(field) && attempt.Settled.TryCell(field, out _)
                                                      && _contestedBy.TryAdd(field, ContestedBy(field, attempt.Core)))
                    found = true;

            if (!found)
                return attempt;
        }
    }

    private static ContestedStatic ContestedBy(FieldDefinition field, CompiledCore core)
    {
        foreach (var method in core.FallbackMethods)
            if (method.CilMethodBody is { } body && body.Instructions.Any(one => ReferenceEquals(one.Operand, field)))
                return new ContestedStatic(
                    method, core.FallbackReasons.GetValueOrDefault(method) ?? "of nothing it states");

        return new ContestedStatic(null, "no kept method of that compile names it");
    }

    private static IReadOnlySet<FieldDefinition> OwnedFields(GuardRestore restore)
    {
        return new HashSet<FieldDefinition>(restore.AddedGuardFields, ReferenceEqualityComparer.Instance);
    }

    private static HashSet<FieldDefinition> NamedStatics(IEnumerable<MethodDefinition> methods)
    {
        var named = new HashSet<FieldDefinition>(ReferenceEqualityComparer.Instance);
        foreach (var method in methods)
        {
            if (method.CilMethodBody is not { } body) continue;
            foreach (var instruction in body.Instructions)
                if (instruction.Operand is FieldDefinition field && field.IsStatic)
                    named.Add(field);
        }

        return named;
    }

    private static IEnumerable<MethodDefinition> SynthesizedRoutines(ModuleDefinition module)
    {
        IReadOnlyList<MethodDefinition> methods = [.. module.GetAllTypes().SelectMany(type => type.Methods)];
        List<MethodDefinition?> found =
        [
            DigitRoutineSynthesis.In(methods),
            DigitRoutineSynthesis.SignedIn(methods),
            ArrayLiteralSynthesis.In(methods)
        ];

        foreach (var (outward, inward) in ArrayMarshalSynthesis.In(methods).Values)
        {
            found.Add(outward);
            found.Add(inward);
        }

        foreach (var (laid, posted) in ArrayMarshalSynthesis.FindHostRunRoutines(methods).Values)
        {
            found.Add(laid);
            found.Add(posted);
        }

        return found.OfType<MethodDefinition>();
    }

    // The readers share static fields with their call sites and must be lifted with the program.
    private IEnumerable<MethodDefinition> AntiDebugReaders()
    {
        if (_antiDebug is null) return [];

        return new[] { _antiDebug.Routine }.SelfAndNested()
            .SelectMany(type => type.Methods)
            .Where(method => method.CilMethodBody is not null);
    }

    // CLR code cannot enter the engine. A string routine is not lifted if a method outside the selection calls it
    // directly or through another routine.
    private IEnumerable<MethodDefinition> StringRunRoutines(
        ModuleDefinition module, IReadOnlySet<MethodDefinition>? selection)
    {
        if (selection is null || _strings.Routines is not { } routines) return [];

        var added = new HashSet<MethodDefinition>(routines.Methods, ReferenceEqualityComparer.Instance);
        var clr = new Queue<MethodDefinition>(module.GetAllTypes()
            .SelectMany(type => type.Methods)
            .Where(method => method.CilMethodBody is not null
                             && !selection.Contains(method)
                             && !added.Contains(method)));
        var called = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
        while (clr.TryDequeue(out var caller))
        {
            if (caller.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
                if (instruction.Operand is MethodDefinition routine && added.Contains(routine) && called.Add(routine))
                    clr.Enqueue(routine);
        }

        return added.Where(routine => !called.Contains(routine));
    }

    private static IReadOnlySet<MethodDefinition>? Close(
        IReadOnlySet<MethodDefinition>? selection, IEnumerable<MethodDefinition> written)
    {
        if (selection is null) return null;

        var closed = new HashSet<MethodDefinition>(selection, ReferenceEqualityComparer.Instance);
        closed.UnionWith(written);
        return closed;
    }

    private static IReadOnlySet<MethodDefinition> GetInitializers(ModuleDefinition module)
    {
        return new HashSet<MethodDefinition>(
            module.GetAllTypes().Select(t => t.GetStaticConstructor()).OfType<MethodDefinition>(),
            ReferenceEqualityComparer.Instance);
    }

    private LiftedPartition Partition(
        ModuleLift lift, MethodDefinition entryMethod, IReadOnlySet<MethodDefinition>? selection)
    {
        var attempt = new List<MethodDefinition> { entryMethod };
        var hardFallback = new List<MethodDefinition>();
        var hardFallbackReasons = new Dictionary<MethodDefinition, string>(ReferenceEqualityComparer.Instance);
        var dissolvedCtors = new List<MethodDefinition>();
        var dissolvedOpenGenericMethods = new List<MethodDefinition>();
        foreach (var method in lift.Methods)
        {
            if (ReferenceEquals(method, entryMethod)) continue;

            // Native methods are partitioned before anything dissolves because they construct and call members as
            // written.
            if (_options.NativeMethods.Contains(method))
            {
                hardFallback.Add(method);
                hardFallbackReasons[method] = "the level beneath kept it as its own algorithm and this level keeps "
                    + "that native";
                continue;
            }
            if (_hostRun.TryGetValue(method, out var shimmed))
            {
                hardFallback.Add(method);
                hardFallbackReasons[method] = shimmed;
                continue;
            }

            if (IsBoundaryMethod(method))
            {
                hardFallback.Add(method);
                hardFallbackReasons[method] = "the host implements the method";
                continue;
            }

            // Unselected methods are also partitioned before anything dissolves.
            if (selection is { } selected && !selected.Contains(method))
            {
                hardFallback.Add(method);
                hardFallbackReasons[method] = "the method was not selected for virtualization";
                continue;
            }

            if (method.IsConstructor && !method.IsStatic
                                       && (GenericSharing.IsTrivialConstructor(method)
                                           || !GenericSharing.BaseCallIsRunnable(method)
                                           || method.DeclaringType is { GenericParameters.Count: > 0 }))
            {
                dissolvedCtors.Add(method);
                continue;
            }

            // Only the specialized clones of an open generic method are ever called.
            if (method.GenericParameters.Count > 0)
            {
                dissolvedOpenGenericMethods.Add(method);
                continue;
            }

            if (LiftableBody.Reads(method, out var probeReason))
            {
                attempt.Add(method);
            }
            else
            {
                hardFallback.Add(method);
                hardFallbackReasons[method] = probeReason ?? "the method could not be lifted";
            }
        }

        return new LiftedPartition
        {
            Attempt = attempt,
            HardFallback = hardFallback,
            Reasons = hardFallbackReasons,
            DissolvedConstructors = dissolvedCtors,
            DissolvedOpenGenerics = dissolvedOpenGenericMethods
        };
    }

    private CompiledCore CompileCore(ModuleDefinition module, MethodDefinition entryMethod, StaticLayout statics,
        IReadOnlyList<MethodDefinition> trampolines, IReadOnlyCollection<MethodDefinition> guardHelpers,
        IReadOnlySet<MethodDefinition> placed, IReadOnlySet<MethodDefinition>? selection)
    {
        var lift = new EchoLifter(
            module, _options.Seed, _options.DisableRuntimeChecks, statics, _options.Boundary,
            _options.Registers, RequireEngine()).LiftAll();

        if (!lift.Methods.Contains(entryMethod, ReferenceEqualityComparer.Instance))
            throw new InvalidOperationException("The entry method was not among the module's lifted methods.");

        if (!LiftableBody.Reads(entryMethod))
            throw new NotSupportedException(
                "The entry method uses IL the VM cannot yet virtualize; a virtualizable entry is required.");

        var partition = Partition(lift, entryMethod, selection);

        // Used to demote methods that would call a fallback method and fail at the binder.
        var callGraph =
            BuildCallGraph([.. lift.Methods]);

        var trampolineSet = new HashSet<MethodDefinition>(trampolines, ReferenceEqualityComparer.Instance);

        // The renamed bodies that virtualized methods may call. The compile loop adds the methods it demotes.
        var retained = new HashSet<MethodDefinition>(partition.HardFallback, ReferenceEqualityComparer.Instance);

        // A blob caller must reach a placed method through its CLR wrapper to enter the level.
        retained.UnionWith(placed);

        // GuardRestore removes synthetic initializer helpers after the compile. A thunk that named one would fail the
        // stub injector.
        var neverCrossable = new HashSet<MethodDefinition>(guardHelpers, ReferenceEqualityComparer.Instance);
        retained.ExceptWith(neverCrossable);

        var compiler = new Compiler(_options, RequireEngine(), statics, lift.SpecializedTypes, _forecast, _memory);
        var request = new CompileRequest
        {
            Methods = partition.Attempt,
            Elements = ElementsOf(module),
            ReadableBodies = [.. lift.Methods],
            TypeShapes = lift.TypeShapes,
            ObjectShapes = lift.ObjectShapes,
            CallGraph = callGraph,
            AdditionalEntries = trampolineSet,
            RenamedBodyMethods = retained,
            NeverCrossable = neverCrossable,
            PlacedMethods = placed
        };

        _compiles++;
        var openMethods = _compiles == 1
            ? OpenTypeMethods(lift.SpecializedTypes.DissolvedOpenTypes, partition.Attempt)
            : [];
        IReadOnlyList<IReadOnlyList<MethodDefinition>> foreseen =
            openMethods.Count == 0 ? _demotions : [openMethods, .. _demotions];
        var outcome = compiler.CompileModuleWithFallback(request, foreseen: foreseen);
        var compiled = outcome.Program;
        var gracefulFallback = outcome.FellBack;
        var fallbackReasons = Merge(partition.Reasons, outcome.Reasons);

        var gracefulSet = new HashSet<MethodDefinition>(gracefulFallback, ReferenceEqualityComparer.Instance);

        var eliminated = _options.EnableDeadMethodElimination && _options.EnableLeafInlining &&
                         !_options.DisableOptimization
            ? FindFullyInlinedCallees(lift, partition.Attempt, entryMethod, gracefulSet, compiler.InlinedCallSites, callGraph)
            : [];

        if (eliminated.Count > 0)
        {
            var drop = new HashSet<MethodDefinition>(eliminated, ReferenceEqualityComparer.Instance);
            outcome = compiler.CompileModuleWithFallback(request with { DropFromBlob = drop }, outcome);
            compiled = outcome.Program;
            gracefulFallback = outcome.FellBack;
            fallbackReasons = Merge(partition.Reasons, outcome.Reasons);
            gracefulSet = new HashSet<MethodDefinition>(gracefulFallback, ReferenceEqualityComparer.Instance);
        }

        _demotions = outcome.Demotions;

        // Abstract methods dissolve like constructors to let the whole abstract base be erased.
        var dissolvedAbstract = new List<MethodDefinition>();
        foreach (var type in module.GetAllTypes())
        {
            if (ToolchainTypes.IsToolchainOwn(type)) continue;
            foreach (var m in type.Methods)
                if (m.IsAbstract && m.CilMethodBody is null)
                    dissolvedAbstract.Add(m);
        }

        // This must follow the compile. An open generic type stays if a CLR body that is kept refers to its members.
        List<MethodDefinition> retainedMethods = [.. partition.HardFallback, .. gracefulFallback];
        var dissolvedOpenGenericTypes =
            OpenGenericMethods(lift.SpecializedTypes.DissolvedOpenTypes, retainedMethods);
        var dissolvedOpenSet =
            new HashSet<MethodDefinition>(dissolvedOpenGenericTypes, ReferenceEqualityComparer.Instance);

        List<MethodDefinition> virtualized =
        [
            .. partition.Attempt.Where(m => !gracefulSet.Contains(m)), .. partition.DissolvedConstructors, .. dissolvedAbstract,
            .. partition.DissolvedOpenGenerics, .. dissolvedOpenGenericTypes
        ];
        List<MethodDefinition> fallbackMethods =
            [.. retainedMethods.Where(m => !dissolvedOpenSet.Contains(m))];

        // The injection plan reads the plain stream.
        var spelled = _options.BuiltSet() is { } chosen
            ? SetEncoder.For(chosen)!.Encode(compiled.Code)
            : compiled.Code;

        // A missed indirect entry would decode a region wrongly. There is no chain unless all of them are enumerated.
        var chain = _options.EnableProtection && compiled.IndirectEntryPoints is { } indirectEntries
            ? RegionChain.Derive(compiled.Code, compiled.BlockStarts, indirectEntries, 0, _options.Registers,
                compiled.AlwaysTakenJumps)
            : null;

        // A guarded region is encoded under what the secret derives. A run that derives anything else reads garbage
        // there.
        var secret = GuardedRegions(compiler, compiled);

        // The opcode byte of every instruction depends on which body reads a container. The bytes are written per
        // reader.
        if (_options.DumpProgramTo is { } dumpTo)
            ProgramDump.Write(
                dumpTo, compiled.Code, ReferenceEquals(spelled, compiled.Code) ? null : spelled,
                compiled.BlockStarts, compiler.MethodBlobAddresses, _options.FusionPlan, compiler.Meaning);

        // The written runtime reads its array cell runs from the blob in pool order and needs every entry. An engine
        // this build emits stores its runs itself and its blob contains only strings.
        var container = new ProgramContainer(
            _options, spelled, compiled.BlockStarts,
            RequireEngine().Emits ? compiler.Constants.Texts() : compiler.Constants.Positions(), chain, secret)
        {
            GuardedPrograms = GuardedPrograms(compiler, secret),
            Runs = RequireEngine().Emits ? Array.Empty<long[]?>() : compiler.Constants.Runs()
        };
        var plan = InjectionPlan.FromCode(compiled.Code, _options.Boundary);

        var entryAddresses = new int[trampolines.Count];
        for (var ordinal = 0; ordinal < trampolines.Count; ordinal++)
        {
            var trampoline = trampolines[ordinal];
            if (gracefulSet.Contains(trampoline) ||
                !compiler.MethodBlobAddresses.TryGetValue(trampoline, out var address))
            {
                // A resumption nothing can enter only demotes the host calls that wanted it.
                if (StateMachineResumption.IsResumption(trampoline))
                {
                    entryAddresses[ordinal] = -1;

                    continue;
                }

                throw new NotSupportedException(
                    $"'{trampoline.FullName}' was exported but its entry could not be virtualized "
                    + $"({fallbackReasons.GetValueOrDefault(trampoline, "it did not reach the blob")}).");
            }

            entryAddresses[ordinal] = address;
        }

        return new CompiledCore
        {
            EntryProgram = compiled,
            Container = container,
            Meaning = compiler.Meaning,
            Plan = plan,
            VirtualizedMethods = virtualized,
            FallbackMethods = fallbackMethods,
            Externals = compiler.Externals,
            Constants = compiler.Constants,
            FaultBits = compiler.ExceptionTypes?.HashedBits(),
            FallbackReasons = fallbackReasons,
            FlagAdjacency = compiler.FlagAdjacency,
            EntryAddresses = entryAddresses,
            ProgramPositions = compiler.MethodProgramPositions,
            SecretRegions = secret.Count,
            TypeLayout = compiler.TypeLayout
        };
    }

    private ITargetEngine RequireEngine()
    {
        return _engine
               ?? throw new InvalidOperationException(
                   "No engine has been chosen for this build and a lowering has no description to read a geometry or a "
                   + "price from.");
    }

    private static string RootCause(Exception refusal)
    {
        var cause = refusal;
        while (cause.InnerException is { } inner) cause = inner;

        return cause switch
        {
            UnsupportedIlException { Instruction: { } at, Method: { } method } =>
                $"{cause.Message} The instruction is `{at}` in {method.FullName}.",
            UnsupportedIlException { Instruction: { } at } => $"{cause.Message} The instruction is `{at}`.",
            _ => cause.Message
        };
    }

    private IReadOnlySet<MethodDefinition> GetGuardRefusals(ModuleDefinition module)
    {
        var refused = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
        var statics = StaticLayout.Build(module, _options.Memory);
        while (statics.GuardedInitializers.Count > 0)
        {
            var probe = new EchoLifter(
                module, _options.Seed, _options.DisableRuntimeChecks, statics, _options.Boundary,
                _options.Registers, RequireEngine()).LiftAll();

            // Instance constructors dissolve. Leaving them in would make a method that calls one fail the compile.
            var virtualizable = new HashSet<MethodDefinition>(
                probe.Methods
                    .Where(m => m is not { IsConstructor: true, IsStatic: false })
                    .Where(LiftableBody.Reads),
                ReferenceEqualityComparer.Instance);

            var callGraph =
                BuildCallGraph([.. probe.Methods]);

            List<(MethodDefinition Cctor, MethodDefinition Blocked)> broken = [];
            foreach (var guarded in statics.GuardedInitializers)
                if (FirstUnvirtualizable(guarded.Cctor, callGraph, virtualizable) is { } blocked)
                    broken.Add((guarded.Cctor, blocked));

            if (broken.Count == 0)
                break;

            foreach (var (c, blocked) in broken)
            {
                refused.Add(c);
                _unrun.TryAdd(c, blocked);
            }
            statics = StaticLayout.Build(module, refused, _options.Memory);
        }

        return refused;
    }

    private static IReadOnlyDictionary<MethodDefinition, string> Merge(
        IReadOnlyDictionary<MethodDefinition, string> hard,
        IReadOnlyDictionary<MethodDefinition, string> graceful)
    {
        var merged = new Dictionary<MethodDefinition, string>(hard, ReferenceEqualityComparer.Instance);
        foreach (var (method, reason) in graceful)
            merged[method] = reason;
        return merged;
    }

    private void FinishShapes(IReadOnlyList<MethodDefinition> built)
    {
        RoundTripShapes(built);

        // Add the region last. A round trip refuses a body that has one and a reorder ignores it.
        foreach (var shape in built) BodyRegionWrap.Wrap(shape);
    }

    private void RoundTripShapes(IReadOnlyList<MethodDefinition> built)
    {
        if (_options.RoundTripBodies is null || !_options.RoundTripBuiltShapes) return;

        foreach (var shape in built)
            RuntimeRoundTrip.Rewrite(shape, _options.Keys.DiversificationSeed, _options.Boundary);
    }

    private bool IsBoundaryMethod(MethodDefinition method)
    {
        return ReferenceEquals(method, _values.GetOrdinal) || ReferenceEquals(method, _values.Binds)
                                                           || _values.DelegateEntries.Contains(method);
    }
}
