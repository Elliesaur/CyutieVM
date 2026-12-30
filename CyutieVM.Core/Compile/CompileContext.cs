using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.ExceptionHandling;
using CyutieVM.Core.Compile.Inlining;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Compile.Scheduling;
using CyutieVM.Core.Crypto.Watermark;
using CyutieVM.Core.EGraph.Extraction;
using CyutieVM.Core.Front.Analysis;
using CyutieVM.Core.Front.Arrays;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Passes.Analyses;
using CyutieVM.Core.Protection.Encoding;
using CyutieVM.Core.Select.Lowering;
using CyutieVM.Core.Select.Lowering.Rules;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile;

/// <summary>Represents the facts fixed once per compile: shapes, lookups and the key schedule.</summary>
internal sealed record CompileContext
{
    private static readonly ITargetEngine DefaultEngine = TargetEngine.Runtime(0);

    public static CompileContext Empty { get; } = new()
    {
        Registers = RegisterLayout.Canonical,
        Memory = MemoryMap.Canonical,
        Boundary = BoundaryLayout.Canonical,
        Statics = StaticLayout.Empty,
        Engine = DefaultEngine,
        Geometry = DefaultEngine.GeometryOf(StaticLayout.Empty, null),
        Elements = ElementLayout.CellEach
    };

    public ulong Seed { get; init; }

    /// <summary>Gets the three registers this build does not allocate.</summary>
    public required RegisterLayout Registers { get; init; }

    public required MemoryMap Memory { get; init; }

    public required BoundaryLayout Boundary { get; init; }

    public ExtractionPolicy Extraction { get; init; }

    /// <summary>Gets the layout of each shaped type by type id.</summary>
    public IReadOnlyDictionary<int, TypeShape> TypeShapes { get; init; } = new Dictionary<int, TypeShape>();

    public IReadOnlyDictionary<TypeDefinition, TypeShape> ObjectShapes { get; init; } =
        new Dictionary<TypeDefinition, TypeShape>();

    /// <summary>
    ///     Gets the clones of the generic instantiations that cannot share the shape of their open definition.
    /// </summary>
    public SpecializedTypes SpecializedTypes { get; init; } = SpecializedTypes.Empty;

    public ExternalResolver? Externals { get; init; }

    public ConstantPool? Constants { get; init; }

    public required StaticLayout Statics { get; init; }

    public required ITargetEngine Engine { get; init; }

    public required IFormGeometry Geometry { get; init; }

    public LoweringRuleRegistry Rules { get; init; } = LoweringRules.Default;

    /// <summary>
    ///     Gets the program index of the method a <c>call</c> operand names. A <c>null</c> lookup makes every call
    ///     external.
    /// </summary>
    public Func<IMethodDescriptor, int?>? InternalCallee { get; init; }

    public Func<int, MethodDefinition?>? BodyAt { get; init; }

    public NonRaisingMethods NonRaising { get; init; } = NonRaisingMethods.None;

    /// <summary>Gets the methods that cannot raise if the framework members a filter may call do not raise.</summary>
    public NonRaisingMethods NonRaisingInFilter { get; init; } = NonRaisingMethods.None;

    public Func<int, IMethodDescriptor, int?>? InterfaceImplementationOf { get; init; }

    public CallResultType? ResultTypeOf { get; init; }

    public Func<FieldDefinition, int?>? ConcreteFieldOf { get; init; }

    /// <summary>The method whose calls derive a key from their argument.</summary>
    public MethodDefinition? SecretUnlock { get; init; }

    /// <summary>The routine a builder uses to write the characters of a whole number.</summary>
    public MethodDefinition? DigitRoutine { get; init; }

    /// <summary>The routine a builder uses to write the characters of a signed number.</summary>
    public MethodDefinition? SignedDigitRoutine { get; init; }

    /// <summary>Gets the routines that copy an array to the host and back by element type.</summary>
    public IReadOnlyDictionary<string, (MethodDefinition Outward, MethodDefinition Inward)> ArrayMarshals { get; init; } =
        new Dictionary<string, (MethodDefinition Outward, MethodDefinition Inward)>();

    /// <summary>Gets the routine that copies a run of cells into an array.</summary>
    public MethodDefinition? LiteralWriter { get; init; }

    /// <summary>Gets the routines that copy a run made by the host into the engine and back by element type.</summary>
    public IReadOnlyDictionary<string, (MethodDefinition FromHost, MethodDefinition ToHost)> HostRunRoutines { get; init; } =
        new Dictionary<string, (MethodDefinition FromHost, MethodDefinition ToHost)>();

    /// <summary>Gets the element types of the arrays framework calls return that are copied into the engine.</summary>
    public CopiedArrayTypes CopiedArrays { get; init; } = CopiedArrayTypes.None;

    /// <summary>Gets the element types of the arrays the program makes in the engine's own memory.</summary>
    public AllocatedArrays AllocatedArrays { get; init; } = AllocatedArrays.None;

    public Lazy<ObjectReach>? Reach { get; init; }

    public required ElementLayout Elements { get; init; }

    /// <summary>Gets the methods of the module kept as renamed CLR bodies.</summary>
    public IReadOnlySet<MethodDefinition> OutboundInternalCallees { get; init; } =
        new HashSet<MethodDefinition>();

    /// <summary>Gets the methods placed at a level. Callers reach them by a host call.</summary>
    public IReadOnlySet<MethodDefinition> LeveledMethods { get; init; } =
        new HashSet<MethodDefinition>();

    /// <summary>
    ///     Gets the methods that only the host can call. Their parameters are references made by the host.
    /// </summary>
    public IReadOnlySet<MethodDefinition> HostEnteredMethods { get; init; } =
        new HashSet<MethodDefinition>();

    /// <summary>
    ///     Gets the calling convention partition. A <c>null</c> one makes every callee chosen at run time fall back.
    /// </summary>
    public ConventionPlan? Conventions { get; init; }

    /// <summary>
    ///     Resolves a generic call operand to its specialized clone. A <c>null</c> resolver keeps the operand.
    /// </summary>
    public Func<IMethodDescriptor, IMethodDescriptor>? ResolveGenericCallee { get; init; }

    /// <summary>Gets the convention id of a program index. A <c>null</c> lookup uses the index itself.</summary>
    public Func<int, int>? ConventionIdOf { get; init; }

    /// <summary>Gets how many argument slots a convention id places. A <c>null</c> lookup means the maximum.</summary>
    public Func<int, int>? ArgumentSlotsOf { get; init; }

    /// <summary>Gets the exception type table. A <c>throw</c> is refused without one.</summary>
    public ExceptionTypeTable? ExceptionTypes { get; init; }

    public KeySchedule? SelectionKeys { get; init; }

    /// <summary>Gets the inputs for a hardened choice. Extraction is by cost without them.</summary>
    public HardeningContext? Hardening { get; init; }

    /// <summary>Gets how many of a hundred always taken block edges are written as opaque predicates.</summary>
    public int OpaqueEdges { get; init; }

    /// <summary>Gets how many of this method's blocks are emitted as variants behind a computed jump.</summary>
    public int Dispersal { get; init; }

    /// <summary>Gets the encoder every emitted constant passes through.</summary>
    public ConstantEncoder? ConstantEncoder { get; init; }

    public SetEncoder? SetEncoding { get; init; }

    /// <summary>Gets the emission routine forced on every site.</summary>
    public string? PinnedRoutine { get; init; }

    /// <summary>Whether each SSA value of this method is a handle or a pointer.</summary>
    public ReferenceKindMap<SsaValue>? ReferenceKinds { get; init; }

    public IDictionary<SsaValue, int>? ConcreteTypes { get; init; }

    public SsaFacts<ValueNature>? ProvenValues { get; init; }

    public IReadOnlyDictionary<int, int>? LocalTypes { get; init; }

    /// <summary>
    ///     Gets the path value a method is entered with by its program index. It is <c>null</c> when constants are not
    ///     bound to the route taken.
    /// </summary>
    public Func<int, long>? PathValueOf { get; init; }

    /// <summary>
    ///     Gets how each call site passes the path value on. A <c>null</c> lookup passes a plain difference.
    /// </summary>
    public Func<SiteId, PathMutation>? PathMutationOf { get; init; }

    public bool ProgramRunsFilters { get; init; }

    public int MethodProgramIndex { get; init; }

    public MethodDefinition? Method { get; init; }

    public CallConvention? Convention { get; init; }

    public bool DisableChecks { get; init; }

    /// <summary>Gets the locals a finally reaches. Every write to them must be stored in memory.</summary>
    public IReadOnlySet<SsaVariable>? MemoryVars { get; init; }

    public InlinePolicy? InlinePolicy { get; init; }

    public ICollection<CilInstruction>? InlinedSites { get; init; }

    public IReadOnlyDictionary<CilInstruction, int>? ReturnBufferOffsets { get; init; }

    public IReadOnlyDictionary<object, int>? MemoryBackedSlotOffsets { get; init; }

    public CompileReads? Reads { get; init; }

    /// <summary>
    ///     Returns the context to lower a spliced leaf in. It has the facts of the build and none of the enclosing
    ///     method's.
    /// </summary>
    public CompileContext ForSplicedLeaf(MethodDefinition leaf, CallConvention? convention, bool disableChecks)
    {
        return this with
        {
            Method = leaf,
            Convention = convention,
            DisableChecks = disableChecks,
            MethodProgramIndex = 0,

            // A leaf calls nothing, splices nothing and raises nothing.
            InternalCallee = null,
            InlinePolicy = null,
            InlinedSites = null,
            ExceptionTypes = null,

            // These facts are keyed by the enclosing method's values, locals, sites and frame.
            ReferenceKinds = null,
            ConcreteTypes = null,
            ProvenValues = null,
            LocalTypes = null,
            MemoryVars = null,
            PathValueOf = null,
            PathMutationOf = null,
            ReturnBufferOffsets = null,
            MemoryBackedSlotOffsets = null,

            // These are the protection choices of the enclosing method. They apply to its code after the splice.
            Hardening = null,
            SelectionKeys = null,
            ConstantEncoder = null,
            SetEncoding = null,
            PinnedRoutine = null,
            OpaqueEdges = 0,
            Dispersal = 0
        };
    }
}
