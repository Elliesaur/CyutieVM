using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.ExceptionHandling;
using CyutieVM.Core.Compile.Inlining;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Compile.Scheduling;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.EGraph.Extraction;
using CyutieVM.Core.Front.Analysis;
using CyutieVM.Core.Front.Arrays;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Front.Text;
using CyutieVM.Core.Passes;
using CyutieVM.Core.Passes.Analyses;
using CyutieVM.Core.Protection.Encoding;
using CyutieVM.Core.Compile.Shaping.Blocks;
using CyutieVM.Core.Select;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Lift;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Select.Instructions;
using CyutieVM.Core.Select.Lowering;
using CyutieVM.Core.Select.Registers;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile;

/// <summary>Drives one compilation pass.</summary>
internal sealed partial class Compiler
{
    private const int MaxSaturationNodes = 4_096;

    internal static readonly PassPipeline OptimizationPipeline = new(
        [new Sccp(), new JumpThreading(), new Dce(), new DeadStoreElimination()]);

    private static readonly PassPipeline ConversionPipeline = new([new IfConversion()]);

    private readonly HashSet<int> _entryConventionIds = [];

    private readonly CompileOptions _options;

    private readonly ITargetEngine _engine;

    private readonly SetEncoder? _spelling;

    private MethodDefinition? _secretUnlock;

    private readonly SpecializedTypes _specializedTypes;

    private readonly StaticLayout _statics;

    private Func<int, int> _argumentSlotsOfConvention = static _ => CallConventionSelector.MaxArguments;

    private MethodDefinition? _digitRoutine;

    private NonRaisingMethods _noRaise = NonRaisingMethods.None;

    private NonRaisingMethods _noRaiseInFilter = NonRaisingMethods.None;

    private IReadOnlyDictionary<int, TypeShape> _typeShapes = new Dictionary<int, TypeShape>();

    private IReadOnlyDictionary<TypeDefinition, TypeShape> _objectShapes =
        new Dictionary<TypeDefinition, TypeShape>();

    private ConventionPlan? _conventionPlan;

    private CallBodies _callBodies = new(new Dictionary<TypeDefinition, TypeShape>());

    private IReadOnlyDictionary<MethodDefinition, int> _concreteReturns =
        new Dictionary<MethodDefinition, int>();

    private IReadOnlyDictionary<FieldDefinition, int> _concreteFields =
        new Dictionary<FieldDefinition, int>();

    internal IReadOnlyDictionary<TypeDefinition, int> TypeLayout =>
        _objectShapes.ToDictionary(one => one.Key, one => one.Value.TypeId, ReferenceEqualityComparer.Instance
            as IEqualityComparer<TypeDefinition>);

    private ExceptionTypeTable? _exceptionTypes;

    private FaultChains _faults = FaultChains.Raised;

    private CalleeResolution? _callees;

    private IReadOnlySet<MethodDefinition> _outboundInternalCallees = new HashSet<MethodDefinition>();

    private IReadOnlySet<MethodDefinition> _hostEnteredMethods = new HashSet<MethodDefinition>();

    private IReadOnlySet<MethodDefinition> _placedAtALevel = new HashSet<MethodDefinition>();

    private bool _programRunsFilters;

    private MethodDefinition? _signedDigitRoutine;

    private MethodDefinition? _literalLaying;

    private IReadOnlyDictionary<string, (MethodDefinition Outward, MethodDefinition Inward)> _arrayHostCalls =
        new Dictionary<string, (MethodDefinition Outward, MethodDefinition Inward)>();

    private IReadOnlyDictionary<string, (MethodDefinition FromHost, MethodDefinition ToHost)> _hostRunRoutines =
        new Dictionary<string, (MethodDefinition FromHost, MethodDefinition ToHost)>();

    private CopiedArrayTypes _copiedArrays = CopiedArrayTypes.None;

    private AllocatedArrays _allocatedArrays = AllocatedArrays.None;
    private Lazy<ObjectReach>? _reach;
    private ElementLayout _elements = ElementLayout.CellEach;

    private readonly CompileForecast _forecast;

    private readonly CompileMemory? _memory;

    public Compiler(
        CompileOptions options,
        ITargetEngine engine,
        StaticLayout? statics = null,
        SpecializedTypes? specializedTypes = null,
        CompileForecast? forecast = null,
        CompileMemory? memory = null)
    {
        _options = options;
        _engine = engine;
        _statics = statics ?? StaticLayout.EmptyOver(options.Memory);
        _specializedTypes = specializedTypes ?? SpecializedTypes.Empty;
        _forecast = forecast ?? new CompileForecast();
        _memory = memory;
        _spelling = options.BuiltSet() is { } chosen ? SetEncoder.For(chosen) : null;
    }

    /// <summary>Gets the external methods this compile resolved. <see cref="CompileProgram" /> fills it.</summary>
    public ExternalResolver Externals { get; private set; } = new(BoundaryLayout.Canonical);

    private SetEncoder? Encoder => _spelling;

    private int Threads => Math.Max(1, _options.CompileThreads);

    private StaticLayout StackProgramStatics => StaticLayout.EmptyOver(_options.Memory);

    /// <summary>Gets the exception type table of the last compile.</summary>
    public ExceptionTypeTable? ExceptionTypes => _exceptionTypes;

    public FaultChains Faults => _faults;

    /// <summary>Gets the constants this compile interned. <see cref="CompileProgram" /> fills it.</summary>
    public ConstantPool Constants { get; private set; } = new();

    /// <summary>Gets each <c>call</c> that the last successful compile inlined.</summary>
    public IReadOnlyCollection<CilInstruction> InlinedCallSites { get; private set; } = [];

    /// <summary>Gets the blob address of each method from the last compile.</summary>
    public IReadOnlyDictionary<MethodDefinition, int> MethodBlobAddresses { get; private set; } =
        new Dictionary<MethodDefinition, int>();

    /// <summary>
    ///     Gets which program of the last completed whole-program compile each method was lifted as.
    /// </summary>
    public IReadOnlyDictionary<MethodDefinition, int> MethodProgramPositions { get; private set; } =
        new Dictionary<MethodDefinition, int>();

    /// <summary>Gets the conditional jumps whose flag setter is not immediately before them.</summary>
    public IReadOnlyList<FlagAdjacencyInfo> FlagAdjacency { get; private set; } = [];

    private void RecordFlagAdjacency(int methodIndex, GeneratedCode generated)
    {
        if (generated.FlagAdjacencyViolations.Count == 0) return;

        List<FlagAdjacencyInfo> all = [.. FlagAdjacency];
        foreach (var (jump, setter) in generated.FlagAdjacencyViolations)
            all.Add(new FlagAdjacencyInfo
            {
                MethodIndex = methodIndex, JumpIndex = jump, SetterIndex = setter
            });
        FlagAdjacency = all;
    }

    private CompileNumberings Numberings()
    {
        return new CompileNumberings(Constants, Externals, _engine.Numbering);
    }

    private static int NodeCount(EGraph.EGraph graph)
    {
        var total = 0;
        foreach (var (_, nodes) in graph.Classes())
            total += nodes.Count;
        return total;
    }

    /// <summary>Compiles one stack method.</summary>
    public CompiledMethod CompileMethod(StackMethod method)
    {
        var graph = new EGraph.EGraph();
        var root = new Lifter(
            graph, StackProgramStatics, _options.Boundary, _engine, seed: _options.Seed,
            disableChecks: _options.DisableRuntimeChecks).Lift(method);
        // A lone compile has no convention and receives its arguments in R1 to R(n). The declared count keeps the value
        // pool above them even if an unused argument is optimized away.
        return CompileLifted(graph, root, method.Name, loneArgumentCount: method.ArgumentCount);
    }

    /// <summary>Finishes a compile from a lifted root e-class. Every lifting driver ends here.</summary>
    public CompiledMethod CompileLifted(
        EGraph.EGraph graph,
        EClassId root,
        string name,
        CallConvention? convention = null,
        int addressTakenSlotCount = 0,
        bool isEntryMethod = false,
        Func<int, int>? conventionIdOf = null,
        int loneArgumentCount = 0)
    {
        FlagAdjacency = [];
        var numberings = Numberings();
        var run = new MethodRun(numberings.Reading(), new MeaningLiftTally());
        var generated = CompileLiftedTail(graph, root, convention, addressTakenSlotCount, isEntryMethod, conventionIdOf,
            run, loneArgumentCount, receives: loneArgumentCount, named: name);
        if (!numberings.TryTake(run.Numberings))
            throw new InvalidOperationException(
                "A compile reading this compile's own numberings requested a value the numberings do not have.");

        Meaning.Absorb(run.Tally);
        RecordFlagAdjacency(0, generated);

        return new CompiledMethod
        {
            Name = name,
            Code = generated.Code,
            Handlers = new HandlerTable { Entries = [] },
            BlockStarts = generated.BlockStarts,
            AlwaysTakenJumps = generated.AlwaysTakenJumps
        };
    }

    private ConstantEncoder? EncoderFor(
        int methodProgramIndex, Func<int, int> conventionIdOf, Func<int, long>? pathValueOf)
    {
        return _options.EnableProtection
            ? new ConstantEncoder(
                _options.Keys, methodProgramIndex, _options.Registers,
                pathValueOf?.Invoke(conventionIdOf(methodProgramIndex)) ?? 0, Encoder)
            : null;
    }

    private KeySchedule? SelectionKeysFor()
    {
        return _options.Extraction == ExtractionPolicy.Hardening ? _options.Keys : null;
    }

    private HardeningContext? HardeningFor(int methodProgramIndex)
    {
        return _options.HardeningFor(methodProgramIndex);
    }

    private GeneratedCode CompileLiftedTail(
        EGraph.EGraph graph,
        EClassId root,
        CallConvention? convention,
        int addressTakenSlotCount,
        bool isEntryMethod,
        Func<int, int>? conventionIdOf,
        MethodRun run,
        int loneArgumentCount = 0,
        int methodProgramIndex = 0,
        int receives = 0,
        IReadOnlyList<bool>? held = null,
        string? named = null)
    {
        // The graph comes from a walk and has to be rebuilt first. Comparisons are read before anything rewrites them.
        graph.Rebuild();
        var stated = ComparisonVariance.FindConstantComparisons(graph);
        BlockShaping.For(_options).Shape(graph, methodProgramIndex);

        var context = new CompileContext
        {
            Seed = _options.Seed,
            Registers = _options.Registers,
            Memory = _options.Memory,
            Boundary = _options.Boundary,

            // No static field has to be placed for extraction.
            Statics = StaticLayout.Empty,
            Engine = _engine,
            Geometry = GeometryFor(run, StaticLayout.Empty, null),
            Elements = _elements,
            Extraction = _options.Extraction,
            OpaqueEdges = _options.IdentityPredicates ? _options.OpaqueEdges : 0,
            SetEncoding = Encoder,
            PinnedRoutine = _options.PinnedRoutine,
            ConventionIdOf = conventionIdOf,
            ArgumentSlotsOf = NumbersFor(run, _argumentSlotsOfConvention, static sources => sources.ArgumentSlotsOf),
            PathValueOf = PathValuesFor(run),
            PathMutationOf = PathMutationOf,
            Hardening = HardeningFor(methodProgramIndex),
            ConstantEncoder = EncoderFor(methodProgramIndex, conventionIdOf ?? (static id => id), PathValuesFor(run)),
            MethodProgramIndex = methodProgramIndex,
            ProgramRunsFilters = _programRunsFilters
        };

        var extractor = new Extractor(
            EncodingCostModel.For(context.SetEncoding, context.Engine.Prices), context.Extraction,
            context.Hardening);
        var extraction = extractor.Extract(graph, root);

        ComparisonVariance.Refuse(
            graph, extraction.Choices, [extraction.Root], named ?? $"Program {methodProgramIndex}",
            stated: stated);

        var schedule = new Scheduler().Schedule(extraction);

        // Lifting to meaning changes no byte of the artifact.
        LiftToMeaning(schedule, extraction.Choices, graph, methodProgramIndex, isEntryMethod, receives, held, run);

        return TryWrite(() => new CodeGenerator().Generate(
            schedule,
            RegisterAssigner.Assign(
                schedule, extraction.Choices, _options.Registers, convention, isEntryMethod,
                addressTakenSlotCount, loneArgumentCount),
            extraction.Choices,
            convention,
            isEntryMethod,
            context,
            _options.DisableRuntimeChecks));
    }

    /// <summary>Compiles several methods together into one relocated instruction stream.</summary>
    public CompiledMethod CompileProgram(
        IReadOnlyList<StackMethod> methods,
        int entryIndex,
        IReadOnlyList<TypeShape>? types = null,
        IReadOnlyDictionary<int, int>? conventionOverrides = null)
    {
        return CompileProgramWithLayout(methods, entryIndex, types, conventionOverrides).Compiled;
    }

    /// <summary>Compiles a whole program and reports the address and convention of each method.</summary>
    public ProgramLayout CompileProgramWithLayout(
        IReadOnlyList<StackMethod> methods,
        int entryIndex,
        IReadOnlyList<TypeShape>? types = null,
        IReadOnlyDictionary<int, int>? conventionOverrides = null)
    {
        var typeShapes = (types ?? []).ToDictionary(t => t.TypeId);

        // One resolver and one pool serve the whole program to share thunks and literals between methods.
        Externals = new ExternalResolver(_options.Boundary);
        Constants = new ConstantPool();

        return CompileProgramCore(
            methods.Count,
            entryIndex,
            methods[entryIndex].Name,
            conventionOverrides,
            (methodIndex, convention, isEntryMethod, conventionIdOf, run) =>
            {
                var graph = new EGraph.EGraph();
                var lifter = new Lifter(
                    graph, StackProgramStatics, _options.Boundary, _engine, methods, _options.Seed,
                    typeShapes, run.Numberings.Externals, run.Numberings.Constants, _options.DisableRuntimeChecks,
                    convention);
                var root = lifter.Lift(methods[methodIndex]);
                // The lifter takes slots from the high end of the shared spill band and the register assigner from the
                // low end. The count makes an overlap throw NotSupportedException.
                return CompileLiftedTail(graph, root, convention, lifter.AddressTakenSlotCount, isEntryMethod,
                    conventionIdOf, run, methodProgramIndex: methodIndex, receives: methods[methodIndex].ArgumentCount);
            },
            index => methods[index].Name,
            argumentSlotsOf: index => methods[index].ArgumentCount)!;
    }

    private static bool DerivesFromOneCandidate(MethodDefinition method)
    {
        var parameters = method.Signature?.ParameterTypes;

        return parameters is { Count: 1 }
               && (parameters[0].IsTypeOf("System", "String")
                   || parameters[0] is SzArrayTypeSignature { BaseType: { } element } && element.IsTypeOf("System", "Char"));
    }

    private static int[] ParameterSlotsOf(MethodDefinition method)
    {
        var physical = method.Parameters.Count + (method.IsStatic ? 0 : 1);
        var counts = new int[physical];
        for (var i = 0; i < physical; i++)
        {
            var paramIndex = method.IsStatic ? i : i - 1;
            counts[i] = paramIndex >= 0 && paramIndex < method.Parameters.Count
                                        && StructFieldAccess.StructTypeOf(method.Parameters[paramIndex].ParameterType)
                                            is { } structType
                ? StructFieldAccess.LeafFields(StructShape.FromTypeDefinitionRecursive(structType)).Count()
                : 1;
        }

        StructFieldAccess.ComputeFlatArgumentLayout(counts, out var flatStart, out _);
        if (method.IsStatic) return flatStart;

        var declared = new int[method.Parameters.Count];
        for (var i = 0; i < declared.Length; i++)
            declared[i] = flatStart[i + 1];
        return declared;
    }

    private static int ArgumentSlotsOf(MethodDefinition method)
    {
        return FlatArgumentSlots.ReceivedCount(method);
    }

    /// <summary>Compiles the methods of a module into one blob. The entry is first.</summary>
    public CompiledMethod CompileModule(
        IReadOnlyList<MethodDefinition> methods,
        IReadOnlyDictionary<int, TypeShape> typeShapes,
        IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes)
    {
        return CompileModuleWithLayout(methods, typeShapes, objectShapes).Compiled;
    }

    /// <summary>Compiles as <see cref="CompileModule" /> does and returns the <see cref="ProgramLayout" />.</summary>
    public ProgramLayout CompileModuleWithLayout(
        IReadOnlyList<MethodDefinition> methods,
        IReadOnlyDictionary<int, TypeShape> typeShapes,
        IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes)
    {
        return CompileModuleWithLayout(
            new CompileRequest
            {
                Methods = methods,
                Elements = methods.FirstOrDefault()?.DeclaringModule is { } module
                    ? ElementLayout.Of(module)
                    : ElementLayout.CellEach,
                TypeShapes = typeShapes,
                ObjectShapes = objectShapes
            },
            tagFailures: false,
            outbound: null)!;
    }

    private ProgramLayout? CompileModuleWithLayout(
        CompileRequest request,
        bool tagFailures,
        IReadOnlySet<MethodDefinition>? outbound,
        IReadOnlySet<MethodDefinition>? probed = null)
    {
        var methods = request.Methods;
        var callGraph = request.CallGraph;
        var dropFromBlob = request.DropFromBlob;
        var additionalEntries = request.AdditionalEntries;

        // These are locals because the polymorphic rebuild below replaces them.
        var typeShapes = request.TypeShapes;
        var objectShapes = request.ObjectShapes;

        _outboundInternalCallees = outbound ?? new HashSet<MethodDefinition>();

        _hostEnteredMethods = HostEnteredMethods.In(methods);
        _digitRoutine = DigitRoutineSynthesis.In(methods);
        var reachable = methods.Concat(request.SlotOrder ?? []);
        _noRaise = CfgCodeGenerator.FindNonRaisingMethods(reachable, false);
        _noRaiseInFilter = CfgCodeGenerator.FindNonRaisingMethods(reachable, true);
        _signedDigitRoutine = DigitRoutineSynthesis.SignedIn(methods);
        _literalLaying = ArrayLiteralSynthesis.In(methods);
        _arrayHostCalls = ArrayMarshalSynthesis.In(methods);
        _hostRunRoutines = ArrayMarshalSynthesis.FindHostRunRoutines(methods);
        _copiedArrays = _options.ReadsLevelOutput ? CopiedArrayTypes.None : new CopiedArrayTypes(_hostRunRoutines.Keys);
        _allocatedArrays = methods.FirstOrDefault()?.DeclaringModule is { } module
            ? AllocatedArrays.Of(module)
            : AllocatedArrays.None;
        _reach = methods.FirstOrDefault()?.DeclaringModule is { } read
            ? new Lazy<ObjectReach>(() => ObjectReach.Of(read))
            : null;
        _elements = request.Elements;
        _programRunsFilters = ProgramFilters.AreDeclaredBy(methods);
        _placedAtALevel = request.PlacedMethods ?? new HashSet<MethodDefinition>();
        Externals = new ExternalResolver(_options.Boundary);
        Constants = new ConstantPool();

        // Each pass builds its own table from its own methods to keep raise masks and catch masks in agreement.
        _exceptionTypes = ExceptionTypeTable.Build(methods, _options.Seed);

        // Lifted raises and lowered raises must take their faults from the same method set.
        _faults = ThrownFaults.In(_faults, methods);

        // Starts this pass's programs. Only the last pass ends up in the blob.
        Meaning.Pass();
        Meaning.Naming(_faults);

        // Clones each reached generic method instantiation into its own program slot. Calls to a clone that cannot be
        // lifted go to the host.
        var specializedMethods = new List<MethodDefinition>();
        var specializedByInstantiation = new Dictionary<Instantiation, MethodDefinition>();

        // A refused clone is mapped back to its instantiation because clones are rebuilt every pass.
        var instantiationOfClone =
            new Dictionary<MethodDefinition, Instantiation>(ReferenceEqualityComparer.Instance);

        foreach (var instantiation in GenericInstantiationClosure.Discover(methods))
        {
            // An instantiation refused in an earlier pass gets no slot. This pass would build the same clone and refuse
            // it again.
            if (_refusedInstantiations.Contains(instantiation)) continue;
            if (instantiation.Def is not MethodDefinition openMethodDef)
                continue;
            if (openMethodDef.IsVirtual) continue;
            if (openMethodDef.DeclaringType is { GenericParameters.Count: > 0 })
                continue;
            if (openMethodDef.CilMethodBody is null) continue;
            if (!instantiation.TypeArgs.All(IsFullyConcrete))
                continue;

            var candidate = GenericMethodSpecializer.Specialize(instantiation);
            if (!CanSpecialize(candidate, typeShapes, objectShapes)) continue;

            specializedByInstantiation[instantiation] = candidate;
            instantiationOfClone[candidate] = instantiation;
            specializedMethods.Add(candidate);
        }

        // A method this pass does not compile leaves a hole. Its slot stays empty and no call resolves to it.
        var laid = request.SlotOrder ?? methods;
        var compiledSet = new HashSet<MethodDefinition>(methods, ReferenceEqualityComparer.Instance);
        List<MethodDefinition> allBodies = [.. laid, .. specializedMethods];
        var holes = new HashSet<int>();
        for (var i = 0; i < laid.Count; i++)
            if (!compiledSet.Contains(laid[i]))
                holes.Add(i);

        List<MethodDefinition> programBodies = [.. methods, .. specializedMethods];

        var methodIndex = new Dictionary<MethodDefinition, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < allBodies.Count; i++)
            if (!holes.Contains(i))
                methodIndex[allBodies[i]] = i;

        // This has to be resolved before lowering because a call to it becomes a host call. A name that matches nothing
        // is refused later.
        _secretUnlock = _options.SecretUnlock is { } named
            ? programBodies.FirstOrDefault(method => method.FullName == named)
            : null;

        // A parameter of neither form is refused here. Refusing at the call site would only demote the calling method
        // and the build would seem to have a derivation.
        if (_secretUnlock is not null && !DerivesFromOneCandidate(_secretUnlock))
            throw new NotSupportedException(
                $"'{_options.SecretUnlock}' is named as the method a secret derives in. A derivation takes only one "
                + "character array the program allocated or one string.");

        // Dispatch vectors need the final program layout. Polymorphic shapes are rebuilt here to replace their
        // placeholder indices.
        if (objectShapes.Any(kv => kv.Value.Layout.IsPolymorphic))
        {
            var resolvedByType = new Dictionary<TypeDefinition, TypeShape>(ReferenceEqualityComparer.Instance);
            var resolvedById = new Dictionary<int, TypeShape>();
            foreach (var (type, shape) in objectShapes)
            {
                var resolved = shape.Layout.IsPolymorphic
                    ? TypeShapeBuilder.FromTypeDefinition(type, shape.TypeId, m =>
                        // An override kept as CLR code has no blob address and its slot records that. This is normal
                        // for the Invoke of a delegate. Sites that read the slot do the refusing.
                        methodIndex.TryGetValue(m, out var mi) ? mi : TypeShapeBuilder.FallenOverrideSlot)
                    : shape;
                resolvedByType[type] = resolved;
                resolvedById[resolved.TypeId] = resolved;
            }

            objectShapes = resolvedByType;
            typeShapes = resolvedById;
        }

        // These are assigned after the block above because every lowering below needs the resolved tables.
        _typeShapes = typeShapes;
        _objectShapes = objectShapes;
        _callBodies = new CallBodies(objectShapes);
        _engine.Relate(() => TypeFamilies.Of(_objectShapes));

        // This must follow the dispatch vectors. A slot with a kept CLR body means the blob allocates no object of that
        // type.
        Meaning.Dissolves(DissolvedObjects.Of(objectShapes, _engine.Accepts.HolderTypes));

        // Resolved here after the clones, slots and wrapped methods are known.
        var callees = new CalleeResolution(
            specializedByInstantiation, _specializedTypes, methodIndex, _placedAtALevel);
        _callees = callees;

        // Methods reachable through the same call chosen at run time get one convention.
        var conventionPlan = ConventionPlanner.Plan(objectShapes, methodIndex, programBodies, callees.Generic);
        _conventionPlan = conventionPlan;
        var conventionOverrides = conventionPlan.Overrides;

        // The call graph must include fallbacks or recursion and reflection targets can be wrongly inlined.
        var inlinePolicy = _options.EnableLeafInlining && !_options.DisableOptimization
            ? new InlinePolicy(callGraph ?? BuildInternalCallGraph(methods),
                guarded: _options.SecretGuards)
            : null;

        // Inlined call sites for dead method elimination. A method's sites are added only after its compile commits.
        var allInlinedSites = new List<CilInstruction>();

        // A dropped callee keeps its index to stay recognisable as internal. It is emitted with no code and the entry
        // is never dropped.
        var emptyBodyIndices = new HashSet<int>(holes);
        if (dropFromBlob is not null)
            foreach (var m in dropFromBlob)
                if (methodIndex.TryGetValue(m, out var di) && di != 0)
                    emptyBodyIndices.Add(di);

        var additionalEntryIndices = new HashSet<int>();
        if (additionalEntries is not null)
            foreach (var m in additionalEntries)
                if (methodIndex.TryGetValue(m, out var ai) && ai != 0)
                    additionalEntryIndices.Add(ai);

        // Kept CLR bodies are read too because they still construct types. An object made in one would otherwise have
        // no proven type.
        List<MethodDefinition> readable = [.. programBodies];
        HashSet<MethodDefinition> already = new(programBodies, ReferenceEqualityComparer.Instance);
        foreach (var body in request.ReadableBodies)
            if (already.Add(body))
                readable.Add(body);

        var returnReadings = ConcreteReturns.Of(readable, _objectShapes, _callBodies);
        _concreteReturns = returnReadings.ProvenTypes;
        _concreteFields = returnReadings.Fields;

        var pass = new ProgramPass
        {
            Bodies = allBodies,
            OwnedCount = laid.Count,
            TagFailures = tagFailures,
            Callees = callees,
            AdditionalEntryIndices = additionalEntryIndices,
            CloneInstantiations = instantiationOfClone,
            Inlining = inlinePolicy,
            Holes = holes
        };

        // Records what each compile reads to let a later pass reuse it. A probe records nothing.
        var sources = probed is null && _memory is not null
            ? Sources(callees, holes, additionalEntryIndices, allBodies, inlinePolicy)
            : null;

        var layout = CompileProgramCore(
            allBodies.Count,
            HostEntryPosition.At,
            allBodies[HostEntryPosition.At].Name!,
            conventionOverrides,
            (methodIdx, convention, isEntryMethod, conventionIdOf, run) =>
                CompileOneMethod(pass, methodIdx, convention, isEntryMethod, conventionIdOf, run),
            index => allBodies[index].FullName,
            emptyBodyIndices,
            index => holes.Contains(index) ? CallConventionSelector.MaxArguments : GetArgumentSlots(pass, index),
            additionalEntryIndices,
            allInlinedSites,
            probed is null
                ? null
                : new HashSet<int>(probed.Where(methodIndex.ContainsKey).Select(method => methodIndex[method])),
            sources,
            index => holes.Contains(index) ? null : allBodies[index]);

        if (layout is null) return null;

        InlinedCallSites = allInlinedSites;

        var blobAddresses = new Dictionary<MethodDefinition, int>(ReferenceEqualityComparer.Instance);
        foreach (var (method, index) in methodIndex)
            blobAddresses[method] = layout.BaseAddresses[index];
        MethodBlobAddresses = blobAddresses;
        MethodProgramPositions =
            new Dictionary<MethodDefinition, int>(methodIndex, ReferenceEqualityComparer.Instance);

        return layout;
    }

    private GeneratedCode CompileOneMethod(
        ProgramPass pass,
        int methodIdx,
        CallConvention convention,
        bool isEntryMethod,
        Func<int, int> conventionIdOf,
        MethodRun run)
    {
        var method = pass.Bodies[methodIdx];

        conventionIdOf = NumbersFor(run, conventionIdOf, static sources => sources.ConventionIdOf);

        var methodInlinedSites = new List<CilInstruction>();

        GeneratedCode CompileOne(InlinePolicy? ip)
        {
            methodInlinedSites.Clear();

            // An irreducible CFG or an unliftable block throws UnsupportedIlException.
            return CompileMethodViaCfg(
                method, convention, isEntryMethod, conventionIdOf, run, pass, methodIdx, ip, methodInlinedSites);
        }

        try
        {
            var code = CompileOne(pass.Inlining);
            run.InlinedSites.AddRange(methodInlinedSites);
            return code;
        }
        catch (UnsupportedIlException ex)
        {
            // Inlining can make a block too dense for the registers. Retry once without it before demoting the method.
            if (pass.Inlining is not null)
                try
                {
                    var code = CompileOne(null);
                    run.InlinedSites.AddRange(methodInlinedSites);
                    return code;
                }
                catch (UnsupportedIlException)
                {
                    // Falls through to the handling of ex below.
                }

            // A clone's refusal demotes its instantiation because clones are rebuilt every pass.
            if (pass.TagFailures && methodIdx < pass.OwnedCount)
                throw new MethodFallbackSignal(method, ex);
            if (pass.TagFailures && pass.CloneInstantiations.TryGetValue(method, out var refusedOf))
                throw new MethodFallbackSignal(method, refusedOf, ex);
            throw;
        }
    }

    private int GetArgumentSlots(ProgramPass pass, int index)
    {
        try
        {
            return ArgumentSlotsOf(pass.Bodies[index]);
        }
        catch (UnsupportedIlException ex) when (pass.TagFailures && index < pass.OwnedCount)
        {
            throw new MethodFallbackSignal(pass.Bodies[index], ex);
        }
    }

    private GeneratedCode CompileMethodViaCfg(
        MethodDefinition method,
        CallConvention convention,
        bool isEntryMethod,
        Func<int, int> conventionIdOf,
        MethodRun run,
        ProgramPass pass,
        int methodProgramIndex,
        InlinePolicy? ip,
        ICollection<CilInstruction>? inlinedSites)
    {
        // Only a trampoline calls straight into a method placed at a level. The wrapper of that method enters the
        // trampoline.
        var unlessPlaced = run.Reads is { } reading
            ? reading.Read(sources => sources.PlacedMethods.Count != 0
                                      && !sources.AdditionalEntries.Contains(methodProgramIndex))
            : _placedAtALevel.Count != 0 && !pass.AdditionalEntryIndices.Contains(methodProgramIndex);
        Func<IMethodDescriptor, int?>? internalCallee = SlotsFor(
            run, unlessPlaced ? pass.Callees.GetSlot : pass.Callees.SlotOf, unlessPlaced);
        var inlinePolicy = InliningFor(run, ip);
        Func<IMethodDescriptor, IMethodDescriptor>? resolveGenericCallee = run.Reads is { } lowering
            ? descriptor => lowering.Read(sources => sources.Callees.ForLowering(descriptor),
                static resolved => resolved.FullName ?? "unnamed")
            : pass.Callees.ForLowering;
        Func<int, MethodDefinition?>? bodyOfIndex = index =>
            pass.Holes.Contains(index) || index < 0 || index >= pass.Bodies.Count ? null : pass.Bodies[index];

        var cfg = EchoCfg.Build(method);
        var ssa = SsaBuilder.Build(cfg, handlerLocalsInMemory: true);
        // One shaping per method shares its budgets and site numbering across the blocks.
        var shaping = BlockShaping.For(_options);

        if (!_options.DisableOptimization)
            new PassManager(OptimizationPipeline).Run(cfg, ssa);

        // This has to be read before the phis are converted into selects.
        var objectShapes = ObjectShapesFor(run);
        var resultTypes = ResultTypesFor(run);
        var fieldTypes = FieldTypesFor(run);
        var hostEnteredMethods = SetFor(run, _hostEnteredMethods, static sources => sources.HostEntered);

        // A copy routine builds the host's array and its values stay host values.
        var copiedArrays = ArrayMarshalSynthesis.IsCopyRoutine(method) ? CopiedArrayTypes.None : _copiedArrays;
        var provenValues = ValueNatureFlow.Resolve(cfg, ssa,
            new ConcreteTypeRule(method, objectShapes, resultTypes,
                field => fieldTypes(field) ?? ConcreteTypeRule.DeclaredTypeOf(field, objectShapes)),
            method, hostEnteredMethods, copiedArrays);

        // Finds the comparisons that depend on input. Only the arguments of the entry are program input.
        var taintedComparisons = shaping.Aims
            ? new HashSet<CilInstruction>(
                new TaintAnalysis(new DefaultTaintSourceSet(), isEntryMethod).Compute(cfg, ssa)
                    .ComparisonCandidates)
            : new HashSet<CilInstruction>();

        new PassManager(ConversionPipeline).Run(cfg, ssa);

        var blockOrder = cfg.Blocks;

        // Every frame region is placed before any block is lowered to make all blocks agree on the offsets.
        var frame = FrameLayoutPlanner.Plan(method, cfg, ssa, convention,
            isEntryMethod ? EntryConvention(convention, method) : convention, internalCallee,
            resolveGenericCallee, _engine.Accepts.CatchReadsFrame);
        var allocConvention = frame.AllocationConvention;

        // Locals that handlers or resumed runs read live in frame cells. Every write to them must be a store.
        var memoryLocals = cfg.ExceptionHandlers.Count > 0
            ? CfgCodeGenerator.HandlerMemoryLocals(cfg, ssa, _engine.Accepts.CatchReadsFrame)
            : new HashSet<SsaVariable>();

        // This comes after frame planning to give every block the same offset for a value that crosses blocks.
        var reads = run.Reads;
        Func<int, IMethodDescriptor, int?> implementationSlot = reads is null
            ? InterfaceImplementations.For(_objectShapes, internalCallee)
            : (type, contract) => reads.Read(sources => unlessPlaced
                ? sources.ImplementationSlotUnlessPlaced(type, contract)
                : sources.ImplementationSlotOf(type, contract));
        Func<int, MethodDefinition?>? bodyAt = bodyOfIndex is null || reads is null
            ? bodyOfIndex
            : index => reads.ReadMethod(
                sources => index >= 0 && index < sources.Bodies.Count ? sources.Bodies[index] : null);
        var argumentSlots = NumbersFor(run, _argumentSlotsOfConvention, static sources => sources.ArgumentSlotsOf);
        var pathValueOf = PathValuesFor(run);

        var compileContext = new CompileContext
        {
            ReferenceKinds = new ReferenceKindMap<SsaValue>(),
            ConcreteTypes = new Dictionary<SsaValue, int>(),
            ProvenValues = provenValues,
            Seed = _options.Seed,
            Registers = _options.Registers,
            Memory = _options.Memory,
            Boundary = _options.Boundary,
            SetEncoding = Encoder,
            PinnedRoutine = _options.PinnedRoutine,
            TypeShapes = TypeShapesFor(run),
            ObjectShapes = objectShapes,
            Externals = run.Numberings.Externals,
            Constants = run.Numberings.Constants,
            Statics = StaticsFor(run),
            Engine = _engine,
            Geometry = GeometryFor(run, _statics, convention),
            SpecializedTypes = _specializedTypes,
            InternalCallee = internalCallee,
            InterfaceImplementationOf = implementationSlot,
            LocalTypes = LocalConcreteTypes.Of(method, objectShapes, resultTypes, fieldTypes),
            ResultTypeOf = resultTypes,
            ConcreteFieldOf = fieldTypes,
            BodyAt = bodyAt,
            NonRaising = _noRaise,
            NonRaisingInFilter = _noRaiseInFilter,
            DigitRoutine = _digitRoutine,
            SignedDigitRoutine = _signedDigitRoutine,
            LiteralWriter = _literalLaying,
            ArrayMarshals = _arrayHostCalls,
            HostRunRoutines = _hostRunRoutines,
            CopiedArrays = copiedArrays,
            AllocatedArrays = _allocatedArrays,
            Reach = _reach,
            Elements = _elements,
            OutboundInternalCallees = SetFor(run, _outboundInternalCallees, static sources => sources.Outbound),
            LeveledMethods = SetFor(run, _placedAtALevel, static sources => sources.PlacedMethods),
            HostEnteredMethods = hostEnteredMethods,
            Conventions = ConventionsFor(run),
            ResolveGenericCallee = resolveGenericCallee,
            ExceptionTypes = ExceptionTypesFor(run),
            SecretUnlock = _secretUnlock,
            SelectionKeys = SelectionKeysFor(),
            Extraction = _options.Extraction,
            OpaqueEdges = _options.IdentityPredicates ? _options.OpaqueEdges : 0,
            ConventionIdOf = conventionIdOf,
            ArgumentSlotsOf = argumentSlots,
            PathValueOf = pathValueOf,
            PathMutationOf = PathMutationOf,
            Hardening = HardeningFor(methodProgramIndex),
            Dispersal = _options.RespelledArms ? _options.Dispersal : 0,
            ConstantEncoder = EncoderFor(methodProgramIndex, conventionIdOf, pathValueOf),
            MethodProgramIndex = methodProgramIndex,
            ProgramRunsFilters = _programRunsFilters,
            Method = method,
            Convention = convention,
            DisableChecks = _options.DisableRuntimeChecks,
            MemoryVars = memoryLocals,
            InlinePolicy = inlinePolicy,
            InlinedSites = inlinedSites,
            ReturnBufferOffsets = frame.ReturnBufferOffsets,
            MemoryBackedSlotOffsets = frame.MemoryBackedSlotOffsets,
            Reads = reads
        };

        var blockCodes = new Dictionary<Block, BlockCode>();
        foreach (var block in cfg.Blocks)
        {
            var bc = BlockLowerer.Lower(
                block, ssa, compileContext,
                ReferenceEquals(block, frame.ParameterPrologueBlock) ? frame.ParameterPrologueWrites : null);

            // With optimization off this only rebuilds the graph.
            shaping.Shape(bc.Graph, methodProgramIndex, AimedComparisons(bc, taintedComparisons));

            blockCodes[block] = bc;
        }

        var lowered = new LoweredMethod(cfg, ssa, blockCodes, blockOrder, frame.RegionCells)
        {
            ZeroInitializedCells = frame.ZeroInitializedCells
        };

        var allocation = GlobalRegisterAllocator.Allocate(
            cfg, ssa, blockOrder, blockCodes.Values.Select(code => code.Outputs.Count).DefaultIfEmpty(0).Max(),
            _options.Registers, allocConvention, ParameterSlotsOf(method), ArgumentSlotsOf(method),
            _engine.Accepts.MethodWithoutProgram);

        // Lifting to meaning changes no byte of the artifact.
        LiftToMeaning(lowered, allocation, method, methodProgramIndex, isEntryMethod, run);

        return TryWrite(() => CfgCodeGenerator.Generate(
            lowered, allocation, frame, isEntryMethod, compileContext, _options.DisableRuntimeChecks));
    }

    private GeneratedCode TryWrite(Func<GeneratedCode> write)
    {
        if (_engine.Accepts.MethodWithoutProgram) return write();

        try
        {
            return write();
        }
        catch (UnsupportedIlException)
        {
            return new GeneratedCode { Code = [Isa.Not(Operand.Reg(0))], Fixups = [] };
        }
    }

    private static IReadOnlyDictionary<MethodDefinition, IReadOnlyList<MethodDefinition>> BuildInternalCallGraph(
        IReadOnlyList<MethodDefinition> methods)
    {
        var known = new HashSet<MethodDefinition>(methods, ReferenceEqualityComparer.Instance);
        var graph =
            new Dictionary<MethodDefinition, IReadOnlyList<MethodDefinition>>(ReferenceEqualityComparer.Instance);
        foreach (var method in methods)
        {
            var callees = new List<MethodDefinition>();
            var seen = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
            if (method.CilMethodBody is { } body)
                foreach (var ins in body.Instructions)
                    if (ins.Operand is MethodDefinition target && known.Contains(target)
                                                               && !(ins.OpCode.Code == CilCode.Newobj &&
                                                                    target.IsConstructor && !target.IsStatic)
                                                               && seen.Add(target))
                        callees.Add(target);
            graph[method] = callees;
        }

        return graph;
    }
}
