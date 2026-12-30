using CyutieVM.Core.Compile.Depth;
using CyutieVM.Core.Compile.ParserTricks;
using CyutieVM.Core.EGraph.Extraction;
using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Options;
using CyutieVM.Core.Vm;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Vm.Syscalls;
using CyutieVM.Core.Protection.Model;

namespace CyutieVM.Core;

/// <summary>Specifies what a compile does and how strongly it protects its output.</summary>
public sealed record CompileOptions
{
    private readonly int? _dispersal;
    private readonly ExtractionPolicy? _extraction;
    private readonly ulong? _seed;

    /// <summary>Gets the source of every key and every diversifying choice this compilation makes.</summary>
    public KeySchedule Keys { get; init; } = KeySchedule.Development;

    /// <summary>
    ///     Gets the licence of the build or <c>null</c> when it has none. The artifact publishes the licence's
    ///     signature over the mark.
    /// </summary>
    public Licence? Licence { get; init; }

    /// <summary>Gets the per-build seed driving diversification.</summary>
    public ulong Seed
    {
        get => _seed ?? Keys.DiversificationSeed;
        init => _seed = value;
    }

    /// <summary>Gets the methods that outside callers may enter in ordinal order.</summary>
    public IReadOnlyList<MethodDefinition> ExportedMethods { get; init; } = [];

    /// <summary>Gets the methods whose bodies go into the blob or <c>null</c> for every method.</summary>
    public IReadOnlySet<MethodDefinition>? SelectedMethods { get; init; }

    /// <summary>Gets the members outside code binds to by name or <c>null</c> for the default.</summary>
    public IReadOnlySet<MethodDefinition>? PreservedMethods { get; init; }

    internal RegisterLayout Registers =>
        EnableProtection ? RegisterLayout.FromSeed(Seed) : RegisterLayout.Canonical;

    internal MemoryMap Memory =>
        StoredEngine is EngineChoice.Bench ? MemoryMap.FromSeed(Seed) : MemoryMap.Canonical;

    internal BoundaryLayout Boundary =>
        EnableProtection ? BoundaryLayout.FromSeed(Seed) : BoundaryLayout.Canonical;

    internal bool DrawsSet => InstructionSet == InstructionSetSource.Chosen || ReachesALevel;

    internal FusionLimits FusionLimits { get; init; } = FusionLimits.Default;

    /// <summary>Gets the runs this build fuses into operations or <c>null</c> to derive them from a compile.</summary>
    internal FusionPlan? FusionPlan { get; init; }

    internal bool ReachesALevel => Depth > 0 || MethodDepths.Count > 0 || OffloadedCalcs.Count > 0;

    internal int DeepestLevel =>
        Math.Max(Depth, MethodDepths.Count == 0 ? 0 : MethodDepths.Values.Max());

    /// <summary>The level of the outermost interpreter. The host runs its set.</summary>
    internal const int HostRunLevel = 1;

    internal EngineEnvelope Envelope { get; init; } = EngineEnvelope.Anything;

    internal EngineDescription Engine => new()
    {
        Seed = Seed,
        IsSeeded = DrawsSet,
        Level = SetLevel,
        Nesting = Nesting,
        ReachesLevel = ReachesALevel,
        RequestedOperations = RequiredOperations,
        ReservedPositions = FusedPositions,
        FusionPlan = FusionPlan,
        Envelope = Envelope
    };

    /// <summary>Describes the instruction set this build runs. Every call chooses it again.</summary>
    internal SetDefinition DescribeSet()
    {
        return Engine.Describe();
    }

    /// <summary>Gets how many of a chosen set's positions fusion reserves.</summary>
    internal int FusedPositions => FusionPlan?.Reserved ?? Math.Max(FusionLimits.ReservedPositions, 0);

    /// <summary>
    ///     Gets the set this build's shapes write their handlers from or <c>null</c> for the hand written ones.
    /// </summary>
    internal SetDefinition? BuiltSet()
    {
        return Engine.Built();
    }

    internal IReadOnlyList<string> SetRequirements()
    {
        return Engine.Requires;
    }

    internal bool IsInterpreted => Engine.IsInterpreted;

    internal bool HasExplicitSeed => _seed is not null;

    /// <summary>Gets how many injected bodies are written back through the IR.</summary>
    public int? RoundTripBodies { get; init; } = int.MaxValue;

    /// <summary>Gets how many times each injected body is sent through the IR.</summary>
    public int RoundTripPasses { get; init; } = 1;

    /// <summary>Gets whether the shapes this build generates are sent through the IR as well.</summary>
    public bool RoundTripBuiltShapes { get; init; } = true;

    /// <summary>Gets how many injected bodies are known to survive the round trip.</summary>
    public const int SafeRoundTripBodies = 15;

    /// <summary>Gets the extraction policy.</summary>
    public ExtractionPolicy Extraction
    {
        get => _extraction ?? (EnableProtection ? ExtractionPolicy.Hardening : ExtractionPolicy.Cost);
        init => _extraction = value;
    }

    /// <summary>
    ///     Gets the multiple of the cheapest form's cost that <see cref="ExtractionPolicy.Hardening" /> may reach when
    ///     it samples.
    /// </summary>
    public double HardeningBudget { get; init; } = 12.0;

    /// <summary>Gets how many sites per method the MBA expansion pass may give a second equivalent form.</summary>
    public int MbaBudget { get; init; } = 32;

    /// <summary>
    ///     Gets how many comparisons per method the hashed-equality pass may rewrite into a mixed
    ///     form.
    /// </summary>
    public int HashedEqualityBudget { get; init; } = 4;

    /// <summary>Gets the most constants one method's bodies may have encoded.</summary>
    public int ConstantEncodingBudget { get; init; } = 6;

    internal HardeningContext? HardeningFor(int methodProgramIndex)
    {
        return Extraction == ExtractionPolicy.Hardening && !DisableOptimization
            ? new HardeningContext(Keys, methodProgramIndex, HardeningBudget)
            : null;
    }

    /// <summary>Gets the secret a guarded method's code is encrypted under or <c>null</c> for none.</summary>
    public string? Secret { get; init; }

    /// <summary>Gets the full name of the method whose code the secret guards.</summary>
    public string? SecretGuard { get; init; }

    /// <summary>Gets where this build's instruction set comes from.</summary>
    public InstructionSetSource InstructionSet { get; init; } = InstructionSetSource.Machine;

    /// <summary>Gets how the innermost level of a depth build stores its program.</summary>
    public ProgramStorage Storage { get; init; } = ProgramStorage.Chosen;

    /// <summary>
    ///     Gets whether this compile stores its programs as records or <c>null</c> to read the knobs that request a
    ///     set.
    /// </summary>
    internal bool? ProgramsAsRecords { get; init; }

    internal bool InnermostHoldsRecords { get; init; }

    /// <summary>Gets which interpreter of a stack this build's program is written for.</summary>
    public int SetLevel { get; init; }

    /// <summary>Gets the path a dump of the emitted program is written to or <c>null</c> for none.</summary>
    public string? DumpProgramTo { get; init; }

    /// <summary>Gets the emission routine every site must use or <c>null</c> to choose one per site.</summary>
    public string? PinnedRoutine { get; init; }

    /// <summary>Gets how this build's levels relate to the set the host itself runs.</summary>
    public NestingMode Nesting { get; init; } = NestingMode.Forwarded;

    /// <summary>Gets the full names of the methods the secret guards.</summary>
    internal IReadOnlyList<string> SecretGuards =>
        SecretGuard is null
            ? []
            : SecretGuard.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Gets how many rounds the derivation of a secret's key runs.</summary>
    public int SecretRounds { get; init; } = SecretService.Rounds;

    /// <summary>Gets the full name of the method whose calls derive the key or <c>null</c> for none.</summary>
    public string? SecretUnlock { get; init; }

    /// <summary>Gets a value indicating whether encoding, rolling encryption and keyed dispatch are enabled.</summary>
    public bool EnableProtection { get; init; }

    /// <summary>Gets a value indicating whether the program's regions are staged.</summary>
    public bool StageRegions { get; init; } = true;

    internal bool StagesRegions =>
        EnableProtection && (StageRegions || Secret is not null || SecretGuards.Count > 0);

    /// <summary>
    ///     Gets whether the output is published with Native AOT. Only the anti-debug readers that work without an
    ///     assembly and IL are kept.
    /// </summary>
    public bool NativeAot { get; init; }

    /// <summary>
    ///     Gets the system the output is bound to along with its own file. The output then runs only on x64 on that
    ///     system and on the .NET version its input targets.
    /// </summary>
    public BoundSystem StrictBinding { get; init; } = BoundSystem.None;

    internal bool BindsStrictly => StrictBinding is not BoundSystem.None;

    /// <summary>
    ///     Gets whether a program has other threads compile its routines while it starts. A library, a strict build and
    ///     a program for Native AOT never do.
    /// </summary>
    public bool CompilesAhead { get; init; } = true;

    /// <summary>Gets what the artifact does about a rewriting framework or a profiler it finds.</summary>
    public InstrumentationResponse Instrumentation { get; init; } = InstrumentationResponse.Ignored;

    /// <summary>
    ///     Gets how much the artifact reads about its own process and how much of its data an instrumented run
    ///     corrupts.
    /// </summary>
    public AntiDebugLevel AntiDebug { get; init; } = AntiDebugLevel.Off;

    /// <summary>Gets which facts an anti-debug artifact reads.</summary>
    public AntiDebugReaders AntiDebugReaders { get; init; } = AntiDebugReaders.All;

    /// <summary>Gets the full name of the program's keyed method or <c>null</c>.</summary>
    public string? AntiDebugKeyed { get; init; }

    /// <summary>
    ///     Gets the name of the type a compile of this build injected the anti-debug services into or <c>null</c>.
    /// </summary>
    internal string? AntiDebugHolder { get; init; }

    /// <summary>Gets the names of the parser tricks the written image uses.</summary>
    public IReadOnlyList<string> ParserTricks { get; init; } = [];

    /// <summary>Gets how a level's program encodes its opcodes.</summary>
    public LevelOpcodes LevelOpcodes { get; init; } = LevelOpcodes.Encoded;

    /// <summary>Gets how the injected copy's members are named.</summary>
    public InjectedNameStyle NameStyle { get; init; }

    /// <summary>Gets passes to run over the injected runtime after this compiler's own.</summary>
    public IReadOnlyList<IProtectionStage> AdditionalProtectionStages { get; init; } = [];

    /// <summary>Gets which protections this build runs, how much of each and how many times the set repeats.</summary>
    public ProtectionPlan Protections { get; init; } = ProtectionPlan.Default;

    /// <summary>Gets which engine this build writes into the artifact.</summary>
    public EngineChoice StoredEngine { get; init; } = EngineChoice.Generated;

    /// <summary>Gets how many shapes a run's regions are spread across or zero for the single runtime.</summary>
    public int Variant { get; init; }

    /// <summary>Gets how many bodies each level of this build runs.</summary>
    public int LevelBodies { get; init; } = 1;

    /// <summary>Gets whether the program's strings are read as runs of characters.</summary>
    public bool StringRuns { get; init; } = true;

    /// <summary>Gets the most framework members one build copies into the artifact. The rest are host calls.</summary>
    public int CopyLimit { get; init; }

    /// <summary>Gets how many blocks a method emits twice behind a jump through a computed address.</summary>
    public int Dispersal
    {
        get => _dispersal ?? (Variant > 0 || ReachesALevel ? 2 : 0);
        init => _dispersal = value;
    }

    /// <summary>Gets how many of a hundred always taken block edges are written as opaque predicates.</summary>
    public int OpaqueEdges { get; init; } = 45;

    /// <summary>Gets whether the build writes branches behind a predicate that holds at every input.</summary>
    public bool IdentityPredicates { get; init; }

    /// <summary>Gets whether the build rewrites operators as linear forms of other operators.</summary>
    public bool LinearRewrites { get; init; }

    /// <summary>Gets whether the build adds a term that is zero at every input to a constant.</summary>
    public bool ZeroTerms { get; init; }

    /// <summary>Gets whether the build writes the second copy of a run using other operators.</summary>
    public bool RespelledArms { get; init; }

    /// <summary>
    ///     Gets whether the build splits a number into a chosen value and its remainder where no key value reaches it.
    /// </summary>
    public bool LiteralPairs { get; init; }

    /// <summary>
    ///     Gets whether the build splits a constant of each runtime, thunk and wrapper body or adds a pair that
    ///     cancels.
    /// </summary>
    public bool BodySplits { get; init; }

    internal FoldableForms Foldable => new()
    {
        IdentityPredicates = IdentityPredicates,
        LinearRewrites = LinearRewrites,
        ZeroTerms = ZeroTerms,
        RespelledArms = RespelledArms,
        LiteralPairs = LiteralPairs,
        BodySplits = BodySplits
    };

    /// <summary>Gets how many runtimes are packed within one another.</summary>
    public int Depth { get; init; }

    /// <summary>Maps each level number of a build made by re-input to that level's settings.</summary>
    internal IReadOnlyDictionary<int, LevelSettings> LevelSettings { get; init; } = new Dictionary<int, LevelSettings>();

    /// <summary>
    ///     Gets the reasons the level beneath found to isolate its entries or <c>null</c> where no level is beneath.
    /// </summary>
    internal IReadOnlyList<string>? LowerLevelConcurrent { get; init; }

    internal bool ReadsLevelOutput { get; init; }

    internal ProgramChanges ProgramChanges { get; init; }

    /// <summary>
    ///     Gets how many positions the level beneath writes when it opens or zero where no level is beneath.
    /// </summary>
    internal long WrittenBelow { get; init; }

    /// <summary>
    ///     Gets the methods this compile keeps as native code. The level beneath kept them as its algorithms.
    /// </summary>
    internal IReadOnlySet<MethodDefinition> NativeMethods { get; init; } =
        new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);

    /// <summary>Gets the parser tricks the build uses or <c>null</c> where it uses none.</summary>
    internal ParserTrickPlan? TrickPlan { get; init; }

    /// <summary>
    ///     Gets the assemblies besides those of the framework that a clean run may load or <c>null</c> when that is
    ///     unknown.
    /// </summary>
    internal IReadOnlyList<string>? ExpectedAssemblies { get; init; }

    /// <summary>Gets whether the outermost engine of the output is tied to its assembly.</summary>
    internal bool HasIntegrity
    {
        get
        {
            var plan = LevelChain.Applies(this) && LevelSettings.TryGetValue(0, out var top)
                                                && top.Protections is { } stated
                ? ProtectionPlan.Parse(stated, 1)
                : Protections;

            return ProtectionOrder.Of(ProtectionRegistry.Describe(), plan)
                .Any(selected => selected.Protection.Name == ProtectionRegistry.Integrity);
        }
    }

    internal bool FeedsNextLevel { get; init; }

    /// <summary>Gets whether this compile takes in methods of the program besides the level beneath.</summary>
    internal bool MasksValues { get; init; } = true;

    /// <summary>
    ///     Gets the numbers the level beneath states for its own program or <c>null</c> where no level is beneath.
    /// </summary>
    internal IReadOnlySet<long>? NumbersBelow { get; init; }

    /// <summary>Gets the methods this build places at a level and the level of each.</summary>
    public IReadOnlyDictionary<MethodDefinition, int> MethodDepths { get; init; } =
        new Dictionary<MethodDefinition, int>();

    /// <summary>Gets the operations a chosen set must contain whatever this build's seed chooses.</summary>
    public IReadOnlyList<string> RequiredOperations { get; init; } = [];

    /// <summary>Gets the full names of the methods this build may ship readable beside the engine's copy.</summary>
    public IReadOnlyList<string> AcceptedReadable { get; init; } = [];

    /// <summary>
    ///     Gets the runtime's own calcs this build runs at a level. Each is named as a type and a member.
    /// </summary>
    public IReadOnlyList<string> OffloadedCalcs { get; init; } = [];

    /// <summary>Gets how many interpreters sit between an offloaded calc and the machine.</summary>
    public int OffloadLevel { get; init; } = 1;

    /// <summary>Gets a value indicating whether a region is stored again once it has been read.</summary>
    public bool Metamorphic { get; init; }

    /// <summary>Gets a value indicating whether the whole optimization stack is skipped.</summary>
    public bool DisableOptimization { get; init; }

    /// <summary>Gets a value indicating whether runtime checks such as bounds, null and cast are omitted.</summary>
    public bool DisableRuntimeChecks { get; init; }

    /// <summary>
    ///     Gets a value indicating whether eligible static leaf methods are inlined into their call sites.
    /// </summary>
    public bool EnableLeafInlining { get; init; } = true;

    /// <summary>
    ///     Gets a value indicating whether a callee whose every reference was spliced inline is excluded
    ///     from the whole-program blob.
    /// </summary>
    public bool EnableDeadMethodElimination { get; init; } = true;

    /// <summary>Gets how many threads a build uses at once to compile methods or check the forms.</summary>
    public int CompileThreads { get; init; } = Math.Max(1, Environment.ProcessorCount / 2);
}
