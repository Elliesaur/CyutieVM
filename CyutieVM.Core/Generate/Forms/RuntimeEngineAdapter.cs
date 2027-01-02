using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Generate.Providers.Boundary;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Adapts the written runtime to <see cref="ITargetEngine" />.</summary>
internal sealed class RuntimeEngineAdapter : ITargetEngine
{
    // A build with a level copies in every cell of its program and uses the small size. Other builds use the wide one.
    // Its cells are written as the heap allocates them.

    private const int LevelHeapCells = 65_536;

    private const int WideHeapCells = 1 << 27;

    private const long MostTaken = 1L << 26;

    private readonly FormCatalog _catalog;
    private readonly ulong _seed;
    private readonly bool _alone;
    private readonly bool _collects;
    private readonly bool _atLevel;
    private readonly int _taken;
    private FormCostTable? _prices;

    public RuntimeEngineAdapter(ulong seed, bool atLevel = false, bool alone = false)
    {
        _catalog = new FormCatalog(FormCatalog.Providers);
        _seed = seed;
        _atLevel = atLevel;
        _alone = alone;
        Described = RuntimeEngine.Described(seed, _catalog);
        Accepts = Accepted(seed, false, alone);
    }

    private RuntimeEngineAdapter(RuntimeEngineAdapter written, long taken)
    {
        _catalog = written._catalog;
        _seed = written._seed;
        _atLevel = written._atLevel;
        _alone = written._alone;
        _collects = true;
        _taken = (int)Math.Clamp(taken, 0, MostTaken);
        _prices = written._prices;
        Described = written.Described;
        Accepts = Accepted(written._seed, true, written._alone);
    }

    /// <inheritdoc cref="ITargetEngine.Described" />
    public FormDescription Described { get; }

    public FormCostTable Prices =>
        LazyInitializer.EnsureInitialized(ref _prices, () => Described.BuildCostTable(_catalog));

    public EngineAcceptance Accepts { get; }

    /// <inheritdoc cref="ITargetEngine.Emits" />
    public bool Emits => false;

    /// <summary>Gets <see langword="null" />. The written runtime reads a type's key as its own constant.</summary>
    public IdentityRegister? Numbering => null;

    /// <inheritdoc cref="ITargetEngine.GeometryOf(StaticLayout, CallConvention)" />
    public void Relate(Func<TypeFamilies> families)
    {
    }

    public IFormGeometry GeometryOf(StaticLayout statics, CallConvention? convention)
    {
        return new FormGeometry(
            Described, statics, _seed, convention, null, _collects ? HeapRoom() + _taken : 0);
    }

    /// <summary>Returns the geometry one lowering uses. It numbers no type.</summary>
    public IFormGeometry GeometryOf(StaticLayout statics, CallConvention? convention, IdentityRegister? numbering)
    {
        return GeometryOf(statics, convention);
    }

    /// <summary>Returns this engine with the written runtime's own collector for its heap.</summary>
    public ITargetEngine Collecting(long taken)
    {
        return _collects ? this : new RuntimeEngineAdapter(this, taken);
    }

    /// <summary>Throws because this engine emits nothing to fit a program's bounds into.</summary>
    public FormDescription Fitted(ProgramFacts? measured, FaultChains faults, int hostCalls)
    {
        throw new InvalidOperationException(
            "This build uses the written runtime and emits no engine to fit the measured bounds into.");
    }

    public IMethodDescriptor EntryOf(EngineOutput realised)
    {
        var injected = realised.Injected;

        return realised.IsLibrary
            ? injected.VariantStartHost!
            : realised.Deepening && realised.Levelling
                ? injected.DepthAndLevelEntry!
                : realised.Deepening
                    ? injected.DepthEntry!
                    : realised.Levelling
                        ? injected.LevelStart!
                        : injected.VariantEntry!;
    }

    private int HeapRoom()
    {
        return _atLevel ? LevelHeapCells : WideHeapCells;
    }

    private static EngineAcceptance Accepted(ulong seed, bool collects, bool alone)
    {
        return new EngineAcceptance
        {
            MethodWithoutProgram = true,
            WordBody = true,
            UnprovenRefCanLeave = true,
            AddressCheckRaises = true,
            CatchReadsFrame = true,
            BoxFrameworkValueInPlace = true,
            WritesRunsAtOpen = true,
            AtomicAsLoadStore = alone,
            AllocCall = collects ? Boundaries.HeapTakeAt(BoundaryLayout.FromSeed(seed)) : null,
            CollectsHeap = collects,
            CollectorReadsFrames = collects
        };
    }
}
