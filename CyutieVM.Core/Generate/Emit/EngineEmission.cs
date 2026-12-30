using AsmResolver.DotNet;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Emit.Memory;
using CyutieVM.Core.Generate.Executed;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Vm.Heap;

using CyutieVM.Core.Compile.Injection;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Describes an emission's target and the bounds the build requested.</summary>
internal sealed class EngineEmission
{
    private const int BlockRoom = 16;

    private const int PagesReached = 64;

    private const long MemorySlack = 1 << 24;

    public required ModuleDefinition Module { get; init; }

    public required string Namespace { get; init; }

    /// <summary>Gets the description whose forms this emission writes both halves of.</summary>
    public required FormDescription Description { get; init; }

    /// <summary>Gets the run of slots the readers are built under. The requested variant determines it.</summary>
    public required SlotRun Run { get; init; }

    /// <summary>Gets which slot reads which part of the program being compiled.</summary>
    public required VariantAssignment Variant { get; init; }

    /// <summary>Gets the host calls this emission provides itself by the name the programs use.</summary>
    public IReadOnlyDictionary<string, string> HostCalls { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Gets the number of rounds in one key derivation.</summary>
    public required int WorkFactor { get; init; }

    /// <summary>Gets the value that every name this emission declares of its own is chosen from.</summary>
    public required ulong Naming { get; init; }

    public required NameGenerator NameGenerator { get; init; }

    /// <summary>Gets the number of regions the secret guards. A candidate binds the same number of parts.</summary>
    public int Guarded { get; init; }

    /// <summary>Gets the programs this build's secret seals and the secret their numbers are staged under.</summary>
    public LockedPrograms LockedPrograms { get; init; } = LockedPrograms.None;

    /// <summary>Gets the programs stored as records for a handler to execute. No Program form writes them.</summary>
    public IReadOnlySet<int> Executed { get; init; } = new HashSet<int>();

    public ExecutedKnobs Execution { get; init; } = ExecutedKnobs.Plain;

    /// <summary>Gets the seed of this build's own key material. The build's mark determines it.</summary>
    public required ulong Seed { get; init; }

    public IReadOnlyList<MeaningProgram> Programs { get; init; } = [];

    /// <summary>Gets the position of the program a running host starts.</summary>
    public required int Starts { get; init; }

    /// <summary>
    /// Gets whether the host enters this engine only through the program's entry point and therefore only once.
    /// </summary>
    public bool EnteredOnce { get; init; }

    /// <summary>
    /// Gets the strings this build's programs refer to and where the engine writes the characters of each.
    /// </summary>
    public IReadOnlyList<PooledText> Literals { get; init; } = [];

    /// <summary>
    /// Gets the runs of array cells this build's programs copy from and where the engine writes each.
    /// </summary>
    public IReadOnlyList<PooledRun> Runs { get; init; } = [];

    /// <summary>
    /// Gets where the engine writes the sign of a negative number. <c>null</c> means none is written.
    /// </summary>
    public SignRun? Sign { get; init; }

    /// <summary>Gets where the engine opens the program's heap. <c>null</c> means the programs allocate none.</summary>
    public HeapRange? Heap { get; init; }

    /// <summary>Gets whether every allocation is a host call to the collected heap.</summary>
    public bool Collects { get; init; }

    /// <summary>Gets whether this engine reports where its control reached. A level fed upward never does.</summary>
    public bool Traces { get; init; }

    /// <summary>
    /// Gets whether the CLR runs this engine instead of the level above compiling it again. Only then can it relate
    /// values at stores, drop dead instructions, reuse tabled host objects and have the host copy its runs.
    /// </summary>
    public bool RunByClr { get; init; } = true;

    /// <summary>
    /// Gets whether the engine runs from an assembly it can read. A program published with Native AOT does not.
    /// </summary>
    public bool HasAssembly { get; init; } = true;

    /// <summary>
    /// Gets the system the engine binds itself to along with its file in ways that work on one .NET version only.
    /// </summary>
    public BoundSystem StrictBinding { get; init; }

    /// <summary>Gets what the engine looks for in its process. Its numbers depend on finding none of it.</summary>
    public IReadOnlyList<ProcessWatch> Watches { get; init; } = [];

    /// <summary>Gets what the parser tricks of the build offer with one entry for each reading to make of it.</summary>
    public IReadOnlyList<OfferKind> Offers { get; init; } = [];

    /// <summary>Gets the names of the assemblies a clean run may load beside those of the framework.</summary>
    public IReadOnlyList<string> ExpectedAssemblies { get; init; } = [];

    /// <summary>Gets whether the engine computes on the values of its programs without forming them.</summary>
    public bool MasksValues { get; init; } = true;

    /// <summary>
    /// Gets the numbers the engine beneath states for its own program. <c>null</c> means no engine is beneath.
    /// </summary>
    public IReadOnlySet<long>? NumbersBelow { get; init; }

    /// <summary>Gets the values the objects of the program's types store to tell their type.</summary>
    public IReadOnlySet<long> TypeTags { get; init; } = new HashSet<long>();

    /// <summary>
    /// Gets whether every body asks the JIT to optimize it on first call. Builds with anti-debug readers flag every
    /// body to avoid singling the readers out.
    /// </summary>
    public bool OptimizedAtOnce { get; init; }

    /// <summary>Gets which of those programs a running host reaches and which host calls those name.</summary>
    public HostPrograms Reached { get; init; } = HostPrograms.Nothing;

    /// <summary>Maps the name of each host call this build's programs use to the host member it reaches.</summary>
    public IReadOnlyDictionary<string, IMethodDescriptor> Resolved { get; init; } =
        new Dictionary<string, IMethodDescriptor>(StringComparer.Ordinal);

    /// <summary>
    /// Gets which types have their objects dissolved in this build. The host holds no reference to those objects.
    /// </summary>
    public DissolvedObjects Dissolved { get; init; } = DissolvedObjects.None;

    /// <summary>Maps the ordinal a program uses for each of the host's own types to the type.</summary>
    public IReadOnlyDictionary<int, ITypeDefOrRef> Types { get; init; } = new Dictionary<int, ITypeDefOrRef>();

    /// <summary>Gets whether anything in this build reads or gives a key to a staged part.</summary>
    public bool Stages =>
        Description.Set.Needs(Requirement.Readiness)
        && (Guarded > 0
            || LockedPrograms.Programs.Count > 0
            || Programs.Any(program => program.Operations.Any(operation => operation.Effect is MeaningEffect.Ready)));

    /// <summary>
    /// Gets the number of positions the engine writes in its Store, isolation table and heap tables when it opens.
    /// </summary>
    public long PositionsWritten
    {
        get
        {
            long written = 0;
            if (Description.Forms.ContainsKey(Requirement.Store))
            {
                // A Store array covers every address its classes are placed at and can exceed their bounds. Opening a
                // large paged array writes only its page table and the pages that receive values.
                var paged = false;
                foreach (var width in ArrayWidths())
                {
                    paged |= width >= IlTarget.PagedFrom;
                    written += width >= IlTarget.PagedFrom
                        ? (width + ActivationBlocks.PageSize - 1) / ActivationBlocks.PageSize
                        : width;
                }

                if (paged) written += MemoryPositions() + MemorySlack;
            }

            // An isolating engine runs every entry and nested entry in its own block beside the opening block. A block
            // contains a page table for the entry's runs and the pages reached.
            if (Description.Set.Needs(Requirement.Isolation))
                written += BlockRoom * ((IsolatedSpace.OwnedBy(Description) / ActivationBlocks.PageSize)
                                      + (PagesReached * ActivationBlocks.PageSize)
                                      + Providers.ExtentAndLifetime.Extents.NestedWhereUnbounded);

            if (Collects && Heap is not null) written += CollectedHeap.Tables * CollectedHeap.FirstTableSize;

            return written;
        }
    }

    public EngineEmission Providing(string hostCall)
    {
        Dictionary<string, string> hostCalls = new(HostCalls, StringComparer.Ordinal) { [hostCall] = hostCall };

        return new EngineEmission
        {
            Module = Module,
            Namespace = Namespace,
            Description = Description,
            Run = Run,
            Variant = Variant,
            HostCalls = hostCalls,
            WorkFactor = WorkFactor,
            Naming = Naming,
            NameGenerator = NameGenerator,
            Guarded = Guarded,
            LockedPrograms = LockedPrograms,
            Executed = Executed,
            Execution = Execution,
            Seed = Seed,
            Programs = Programs,
            Starts = Starts,
            EnteredOnce = EnteredOnce,
            Literals = Literals,
            Runs = Runs,
            Sign = Sign,
            Heap = Heap,
            Collects = Collects,
            Traces = Traces,
            RunByClr = RunByClr,
            HasAssembly = HasAssembly,
            StrictBinding = StrictBinding,
            Watches = Watches,
            ExpectedAssemblies = ExpectedAssemblies,
            Offers = Offers,
            MasksValues = MasksValues,
            NumbersBelow = NumbersBelow,
            TypeTags = TypeTags,
            OptimizedAtOnce = OptimizedAtOnce,
            Reached = Reached,
            Resolved = Resolved,
            Dissolved = Dissolved,
            Types = Types
        };
    }

    private long MemoryPositions()
    {
        if (!Description.Forms.ContainsKey(Requirement.Store)) return 0;

        var bound = Description.Of(Requirement.Store).Parameters.Number(StoredClasses.Bounded(LifetimeClass.Dynamic));
        long laid = 0;
        foreach (var (from, to) in MemoryClear.RunsToClear(Description, bound, Collects ? Heap : null)) laid += to - from;

        return laid;
    }

    private IReadOnlyList<long> ArrayWidths()
    {
        var store = Description.Of(Requirement.Store);
        if (!Description.Forms.ContainsKey(Requirement.ExtentAndLifetime)
            || FormCatalog.ProviderOf(Description.Of(Requirement.ExtentAndLifetime)) is not IExtentAndLifetimeForm extent)
            return [Enum.GetValues<LifetimeClass>().Sum(lifetime => store.Parameters.Number(StoredClasses.Bounded(lifetime)))];

        var granted = Description.Of(Requirement.ExtentAndLifetime).Parameters;
        var form = FormCatalog.StoreOf(Description, "the engine");
        SortedDictionary<int, (long Widest, long Bounds)> arrays = [];
        foreach (var lifetime in StoredClasses.Every)
        {
            var bound = extent.Bound(lifetime, granted);
            if (bound < 1 || form.ArrayOf(lifetime, store.Parameters) is not { } array) continue;

            var (widest, bounds) = arrays.GetValueOrDefault(array);
            arrays[array] = (Math.Max(widest, extent.AddressOf(lifetime, bound - 1, granted) + 1), bounds + bound);
        }

        List<long> widths = [.. arrays.Values.Select(one => Math.Max(one.Widest, one.Bounds))];

        if (form.ArrayOf(LifetimeClass.Temporary, store.Parameters) is null)
            widths.Add(store.Parameters.Number(StoredClasses.Bounded(LifetimeClass.Temporary)));

        return widths;
    }
}
