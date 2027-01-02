using CyutieVM.Core.Compile;
using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Compile.Options;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Generate.Providers.Boundary;
using CyutieVM.Core.Generate.Providers.ExtentAndLifetime;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

internal sealed class DescriptionEngineAdapter : ITargetEngine
{
    private const int CollectedHeapCells = 1 << 28;

    private const long MostTaken = 1L << 26;

    private readonly FormCatalog _catalog;
    private readonly FormComposer _composer;
    private readonly EngineEnvelope _envelope;
    private readonly IdentityRegister? _numbering;
    private readonly ulong _seed;
    private readonly int _allocationHostCall;
    private readonly int _hostObjectCheck;
    private readonly bool _collects;
    private readonly int _taken;
    private readonly ReadOnlyMemory<byte> _watermark;
    private FormCostTable? _prices;

    public DescriptionEngineAdapter(ModuleFacts scan, CompileOptions options, HostObjectTypes? hostObjects = null)
    {
        _catalog = new FormCatalog(FormCatalog.Providers);
        _composer = new FormComposer(_catalog);
        _seed = options.Seed;
        _envelope = Homed(KnobMeaning.Apply(options), scan);
        _allocationHostCall = Boundaries.HeapTakeAt(options.Boundary);
        _hostObjectCheck = Boundaries.HostObjectCheckAt(options.Boundary);

        var chosen = RequirementSet.FromScan(scan, options);
        _watermark = options.EnableProtection ? Watermark.Publish(options.Keys, options.Licence) : default;
        Described = _envelope.Supplied is null
            ? _composer.Draw(chosen, options.Seed, _envelope, _watermark)
            : Marked(FormDescription.OverPinned(_envelope, chosen));

        _composer.Check(Described);
        Accepts = Accepted(hostObjects ?? HostObjectTypes.None);
        _numbering = Described.Set.Needs(Requirement.Identity)
            ? new IdentityRegister(CountDistinguishedTypes(Described))
            : null;
    }

    private DescriptionEngineAdapter(DescriptionEngineAdapter picked, long taken)
    {
        _catalog = picked._catalog;
        _composer = picked._composer;
        _envelope = picked._envelope;
        _numbering = picked._numbering;
        _seed = picked._seed;
        _watermark = picked._watermark;
        _allocationHostCall = picked._allocationHostCall;
        _hostObjectCheck = picked._hostObjectCheck;
        _collects = true;
        _taken = (int)Math.Clamp(taken, 0, MostTaken);
        Described = picked.Described;
        Accepts = Accepted(picked.Accepts.HolderTypes);
    }

    public FormDescription Described { get; }

    public FormCostTable Prices =>
        LazyInitializer.EnsureInitialized(ref _prices, () => Described.BuildCostTable(_catalog));

    public EngineAcceptance Accepts { get; }

    public bool Emits => true;

    public IdentityRegister? Numbering => _numbering;

    public void Relate(Func<TypeFamilies> families)
    {
        if (_numbering is null) return;

        var chosen = Described.Of(Requirement.Identity);
        if (FormCatalog.ProviderOf(chosen) is IFamilyForm form)
            _numbering.Relate(form.TagsOver(families(), chosen.Parameters));
    }

    public IFormGeometry GeometryOf(StaticLayout statics, CallConvention? convention)
    {
        return GeometryOf(statics, convention, _numbering);
    }

    public IFormGeometry GeometryOf(StaticLayout statics, CallConvention? convention, IdentityRegister? numbering)
    {
        return new FormGeometry(
            Described, statics, _seed, convention, numbering, _collects ? CollectedHeapCells + _taken : 0);
    }

    public ITargetEngine Collecting(long taken)
    {
        return _collects ? this : new DescriptionEngineAdapter(this, taken);
    }

    public FormDescription Fitted(ProgramFacts? measured, FaultChains faults, int hostCalls)
    {
        var fitted = Declare(Described.Set.Fitting(measured, faults, hostCalls));
        foreach (var (requirement, chosen) in Described.Forms)
            if (!fitted.Chose(requirement, chosen.Form))
                throw new FormCompositionException(
                    $"This build's lowering wrote for {requirement} as '{chosen.Form}' but a fit over the bounds its "
                    + $"lift measured chose '{fitted.Of(requirement).Form}'. The engine it wrote for is not the engine "
                    + "it would contain.");

        foreach (var (requirement, chosen) in fitted.Forms)
            if (!Described.Chose(requirement, chosen.Form))
                throw new FormCompositionException(
                    $"A fit over the bounds this build's lift measured chose {requirement} as '{chosen.Form}' that the "
                    + "lowering did not write for.");

        AssertKeysHold(fitted);

        return fitted;
    }

    public IMethodDescriptor EntryOf(EngineOutput realised)
    {
        return realised.Injected.Engine is { } emitted
            ? emitted.EntryMethod
            : throw new InvalidOperationException(
                "This build emits its engine but nothing published one. There is no member for an entry into it to "
                + "call.");
    }

    private void AssertKeysHold(FormDescription fitted)
    {
        if (_numbering is null) return;

        var picked = Described.Of(Requirement.Identity);
        var fit = fitted.Of(Requirement.Identity);
        if (FormCatalog.ProviderOf(picked) is not IIdentityForm form) return;

        for (var type = 0; type < _numbering.Numbered; type++)
        {
            if (form.KeyOf(type, picked.Parameters) == form.KeyOf(type, fit.Parameters)
                && form.TagFor(type, picked.Parameters) == form.TagFor(type, fit.Parameters))
                continue;

            throw new FormCompositionException(
                $"The Identity form '{picked.Form}' uses a different key for type {type} once the fit has measured "
                + "this build's programs but the lowering baked in the key from the draw.");
        }
    }

    private static int CountDistinguishedTypes(FormDescription described)
    {
        var chosen = described.Of(Requirement.Identity);

        return FormCatalog.ProviderOf(chosen) is IIdentityForm identity
            ? identity.CountTypes(chosen.Parameters)
            : throw new FormCompositionException(
                $"This draw chose Identity as '{chosen.Form}' that decides no distinction. Nothing says how many types "
                + "a build drawing it may name.");
    }

    private static EngineEnvelope Homed(EngineEnvelope envelope, ModuleFacts scan)
    {
        if (!scan.Library) return envelope;

        return envelope with
        {
            BarredHomes =
            [
                .. envelope.BarredHomes,
                StateHomes.Named(StateHome.Object),
                StateHomes.Named(StateHome.Split)
            ]
        };
    }

    private FormDescription Marked(FormDescription description)
    {
        return _watermark.IsEmpty ? description : description.Watermarked(_watermark);
    }

    private FormDescription Declare(RequirementSet set)
    {
        var described = _envelope.Supplied is null
            ? _composer.Draw(set, _seed, _envelope, _watermark)
            : FormDescription.FromEnvelope(_envelope, set);

        _composer.Check(described);

        return described;
    }

    private EngineAcceptance Accepted(HostObjectTypes hostObjects)
    {
        var isolates = Described.Set.Needs(Requirement.Isolation);

        return new EngineAcceptance
        {
            MethodWithoutProgram = false,
            WordBody = false,
            UnprovenRefCanLeave = true,
            RaiseByObject = true,
            BoxFrameworkValueInPlace = true,
            RaiseInFinally = true,
            AllocCall = isolates || _collects ? _allocationHostCall : null,
            HostObjectCheck = Described.Set.Needs(Requirement.Identity) ? _hostObjectCheck : null,
            CollectsHeap = _collects,
            CollectAtEveryCall = _collects && isolates,
            StaticHeapBounded = !_collects,
            HolderTypes = hostObjects,
            AtomicAsLoadStore = true,
            EntriesRunAtOnce = isolates,
            WritesRunsAtOpen = true
        };
    }
}
