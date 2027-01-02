using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Compile;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Generate.Emit.Analysis;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Emit.Memory;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.ExtentAndLifetime;
using CyutieVM.Core.Generate.Providers.Faults;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Walks one description and writes the engine it names into a module.</summary>
internal sealed class EngineEmitter
{
    private const ulong Holding = 0x48_4F_4C_44_49_4E_47_00UL;

    private readonly FormCatalog _catalog;

    public EngineEmitter(FormCatalog catalog)
    {
        _catalog = catalog;
    }

    /// <summary>Emits the engine one description names and returns the APIs the compiler writes against.</summary>
    public EngineApis Emit(
        EngineEmission emission,
        KeySchedule keys,
        InstrumentationResponse instrumentation,
        IEmissionShaping? shaping)
    {
        // The engine itself provides the host call that allocations use with a collected heap.
        ManagedHeap.RefuseAnotherModel(emission);
        var collects = emission.Collects && emission.Heap is not null
                       && ManagedHeap.Wanted(emission, Isolating(emission.Description) is not null);
        if (collects) emission = emission.Providing(EngineHostCalls.HeapTake);

        var description = emission.Description;
        _catalog.AssertServes(description.Set);

        var holder = new TypeDefinition(
            emission.Namespace,
            Named(emission.Naming, emission.NameGenerator),
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.Class,
            emission.Module.CorLibTypeFactory.Object.ToTypeDefOrRef());

        emission.Module.TopLevelTypes.Add(holder);

        var target = new IlTarget(emission.Module, holder, emission.Naming, emission.NameGenerator, Isolating(description))
        {
            RunByClr = emission.RunByClr,
            RelatesAtSites = emission.RunByClr || emission.MasksValues,
            SplitsValues = emission.MasksValues
        };

        // An engine the level above compiles again has no image of its own to read.
        var readsImage = emission is { RunByClr: true, HasAssembly: true }
                         && description.Set.Needs(Requirement.Seed)
                         && (shaping?.ReadsImage ?? true);
        // An engine that looks at its process computes wrong numbers where it finds something. One that does not look
        // binds its key material instead.
        if (readsImage && instrumentation is InstrumentationResponse.Silent)
            instrumentation = InstrumentationResponse.Ignored;

        var kept = AlgorithmClones.CloneInto(
            emission.Module,
            holder,
            emission.Namespace,
            PrimitivesFor(description.Set, emission.Stages),
            emission.WorkFactor,
            emission.Naming,
            emission.NameGenerator,
            instrumentation,
            collects,
            readsImage,
            readsImage ? emission.StrictBinding : BoundSystem.None,
            readsImage ? emission.Watches : []);

        // Declare this before anything requests the host object table and before any reader. A holder keeps its address
        // with the heap and a reader declares the host call that every allocation takes.
        var (home, order) = Homed(description);
        target.Forgets = collects || !(target.Isolates || home is not StateHome.Statics);
        target.Defers = collects && home is not StateHome.Statics && emission.EnteredOnce && !target.Isolates
                        && !description.Set.Needs(Requirement.Suspension);
        if (description.Set.Needs(Requirement.ExtentAndLifetime))
            target.PlaceCells(StoredClasses.ExtentOf(description).Places, emission.Seed);

        var managed = collects ? ManagedHeap.Declare(target, kept.Heap!, emission.Heap!) : null;

        var bound = BoundKeyBytes.Choose(keys, kept.Unmasks);

        var word = readsImage && description.Set.Needs(Requirement.Masking) ? new RunWordProof(target, keys) : null;
        if (description.Set.Needs(Requirement.Masking)) RunWord.SupplyTo(target, keys, word);

        var reading = readsImage
            ? new ImageReading(
                target, keys, kept,
                emission.StrictBinding, emission.Module.OriginalTargetRuntime.Version.Major,
                emission.ExpectedAssemblies, word, emission.Offers)
            : null;

        target.Kept = reading?.Kept;
        kept.SupplyTo(target);

        Stored(target, emission, bound);
        Faulted(target, emission);
        WriteFaults(target, emission);
        Stopped(target, emission);
        EngineTrace.SupplyTo(target, emission.Traces);

        if (description.Set.Needs(Requirement.Faults)) FaultObject.SupplyTo(target);

        var refusals = RefusalWords.Choose(emission.Naming, EngineRefusal.Kinds);
        EngineRefusal.SupplyTo(target, refusals, Chained(emission));
        EngineRefusal.Declare(target, refusals);

        // A build that reads its whole image needs no check of its names. Any other build refuses a run with different
        // names.
        FieldDefinition? nameSlots = null;
        if (reading is null && emission.HasAssembly && description.Set.Needs(Requirement.Seed)
            && (shaping?.FoldsNames ?? true))
        {
            nameSlots = NameFold.Lay(target);
            NameFold.SupplyTo(target, nameSlots);
            NameFold.Declare(target);
        }

        var entries = DeclareEveryHostCall(target, emission);

        var build = new EngineBuild(target, description, emission.Run, emission.Variant);
        target.OpensKeyWords(() => KeyWords.Over(build, target, emission.Seed, keys));
        var published = EmitEveryReader(target, build, description, emission.Stages);
        StagedKeyBytes.SupplyTo(target, build, emission);

        // This must follow the declarations. A callee that reaches a location of this engine calls a Store access
        // member that does not exist earlier.
        var crossed = entries is null
            ? CrossedHostCallees.None
            : entries.Wrote(target, emission, build);

        var words = target.Keys;
        var drive = Driven(build, emission, words);
        target.WriteRuns();

        // This pass must run after the drive and before any body is cut or shaped. It needs every body written and
        // unchanged.
        var space = target.Isolates ? IsolatedSpace.Of(build) : null;
        if (space is not null)
        {
            var returning = emission.Programs.Where(program => program.ReturnsHostObject)
                .Select(program => program.Id).ToHashSet();
            target.Isolate(space, [.. drive.Entries.Values],
                drive.Entries.Where(pair => returning.Contains(pair.Key)).Select(pair => pair.Value).ToHashSet());
        }

        target.PlaceSites();

        // This must follow the isolating pass. The access a collection uses to reach a block's locations then takes
        // that block. It also lets a thread park at every host call an isolated routine makes.
        if (managed is not null)
        {
            managed.Write(target, build, space);
            if (space is not null)
                target.ParkAtEveryHostCall(
                    target.Supplied(EngineHostCalls.HeapTake)
                    ?? throw new EmissionException("The collected heap's host call has no callee."));
        }

        if (space is not null) target.ParkWaitingGates();

        if (target.Intern is { } mints) HostHandles.Behind(mints)?.Forgetting?.Write(target, build);

        target.HideBlocks();

        // Runs after the collection and the table marking to move their roots too. It must run before any body is cut
        // or shaped.
        var housed = target.House(home, order, emission.EnteredOnce, [.. drive.Entries.Values]);

        target.WriteBooks(emission.Seed);
        target.ShareBodies(emission.Seed);

        BodySplitter.Spread(target);

        var declared = target.Declared;

        // Dropped once the shaping is over. No reading may be written into one or be of one.
        var unreached = target.Reaches.Unreached(target.Routines, [.. drive.Entries.Values]);

        var laid = words is { Store: not null } ? words : null;
        laid?.Prepare(declared, target, reading?.Whole is { } whole ? [whole.Read, whole.Limit] : []);
        var predicates = new EnginePredicates(laid, target.Invariants(drive.Nested, drive.Deepest))
        {
            Related = target.Related,
            NoInline = StoreRoutines(build, target, description),
            OutsideLoops = drive.OutsideLoops,
            StatedLoads = target.StatedLoads,
            NumberLoads = target.NumberLoads,
            Reading = reading,
            Unreached = unreached.Select(target.Realises).ToHashSet(),
            PreservesTailCalls = description.Forms.TryGetValue(Requirement.Activation, out var activation)
                             && Providers.Activation.CallProtocols.Of(activation.Parameters) is CallProtocol.Tail
        };
        var numbers = target.NumberLoads.Select(load => load.Operand).OfType<long>().ToHashSet();
        var keyWordReads = shaping?.Shape(declared, predicates) ?? 0;
        reading?.Slices.Close();

        // Drop after every step that passes a member outside this emission because no routine calls such a member. Drop
        // before the verifier and partitioning.
        var swept = target.Drop(unreached);

        // Parameter order must not be chosen here because later passes write calls in the declared order.
        // EngineParameters chooses it at declaration.
        var ordered = 0;

        if (emission.RunByClr) CompactBodies.Compact(declared);

        // This must follow every pass that writes a body because sharing a local depends on every read in the body. It
        // must also run before the verifier.
        SharedLocals.Share(declared);
        if (emission.OptimizedAtOnce) OptimizeAtOnce(declared);

        // Compacting removes what separates a call from the return behind it. A call still in front of a return is a
        // chain and has to be a tail call.
        reading?.Watches.Deal(declared, predicates.Unreached, true);
        TailCalls.Lay(declared);

        target.Partition();
        declared = target.Declared;

        EmissionVerifier.Verify(build);

        if (reading?.Late is { } late)
        {
            List<MethodDefinition> routines =
            [
                .. declared.Methods().Where(
                    method => method.CilMethodBody is not null && !reading.Slices.Reads(method))
            ];
            late.Write(emission.Module, reading, routines, target.NumberLoads, target.StatedLoads);
        }

        reading?.Finish([.. declared.Methods().Where(method => method.CilMethodBody is not null)]);

        kept.Prune();
        if (description.Set.Needs(Requirement.Store))
            drive.CountSites(build.Api(Requirement.Store).EntriesFor(StoredClasses.AddressableLocations));

        return new EngineApis(
            description,
            emission.Run,
            emission.Variant,
            published,
            kept.Requested,
            Counted(declared) + Counted(kept.Landed),
            drive,
            Published(target, drive),
            emission.Starts,
            crossed,
            ModuleNames(target),
            Minting(target, emission),
            bound,
            kept.Refuses,
            Entering(emission))
        {
            Reading = reading,
            Numbers = numbers,
            FormedValues = target.JoinedSplits,
            NameSlots = nameSlots,
            AlgorithmTypes = [.. kept.Algorithms.Select(type => type.FullName)],
            BodiesSwept = swept.Bodies,
            BytesSwept = swept.Bytes,
            ReorderedParameters = ordered,
            Placement = housed,
            KeyWordReads = keyWordReads,
            KeyEdges = predicates.Edges(PredicateKind.KeyWord),
            CorrelatedEdges = predicates.Edges(PredicateKind.Correlated),
            InvariantEdges = predicates.Edges(PredicateKind.Invariant),
            IdentityEdges = predicates.Edges(PredicateKind.Identity),
            KeyWordMoveCount = predicates.Words?.MoveCount ?? 0,
            KeyConstants = predicates.Words?.KeyConstants ?? 0,
            PlainConstants = predicates.Words?.PlainConstants ?? 0,
            MaskedRuns = predicates.Words?.MaskedRuns ?? 0,
            PlainRuns = predicates.Words?.PlainRuns ?? new Dictionary<string, int>()
        };
    }

    private static (StateHome Home, ulong Order) Homed(FormDescription description)
    {
        if (!description.Forms.TryGetValue(Requirement.ExtentAndLifetime, out var extent))
            return (StateHome.Statics, 0);

        return (StateHomes.Of(extent.Parameters), StateHomes.OrderOf(extent.Parameters));
    }

    private static IReadOnlyDictionary<string, string> ModuleNames(IlTarget target)
    {
        Dictionary<string, string> realised = new(StringComparer.Ordinal);
        foreach (var routine in target.Routines)
            realised[routine.Name] = target.Realises(routine).Name?.ToString() ?? string.Empty;

        return realised;
    }

    private static void Stored(
        IlTarget target, EngineEmission emission, BoundKeyBytes? bound)
    {
        var description = emission.Description;
        if (!description.Set.Needs(Requirement.Seed)) return;

        var chosen = description.Of(Requirement.Seed);

        if (FormCatalog.ProviderOf(chosen) is not ISeedForm seed)
            throw new EmissionException(
                $"This draw chose Seed as '{chosen.Form}' and no form of that name recovers a seed from material.");

        // The watermark is written once in the clear as field data and the key material starts with those bytes.
        // Altering a byte changes what every key is recovered from.
        var published = chosen.Parameters.Watermark.Length;
        var marked = published > 0 ? Watermark.Place(target.Holder, chosen.Parameters.Watermark.Span) : null;

        StoredKeyBytes.SupplyTo(
            target, seed.WriteKeyBytes(emission.Seed, chosen.Parameters), bound, marked, published);
    }

    private static MeaningProgram? Entering(EngineEmission emission)
    {
        MeaningProgram? entered = null;
        foreach (var program in emission.Programs)
            if (program.Id == emission.Starts)
                entered = program;

        return entered;
    }

    private static MethodDefinition? Minting(IlTarget target, EngineEmission emission)
    {
        foreach (var program in emission.Programs)
            if (program.Id == emission.Starts && program.Arguments > 0)
                return target.Handles.Interns;

        return target.Intern;
    }

    private static void Faulted(IlTarget target, EngineEmission emission)
    {
        var description = emission.Description;
        if (!description.Set.Needs(Requirement.Faults)) return;

        var chosen = description.Of(Requirement.Faults);
        if (FormCatalog.ProviderOf(chosen) is not IFaultsForm form)
            throw new EmissionException(
                $"This draw chose Faults as '{chosen.Form}' and no form of that name has one.");

        FaultInFlight.SupplyTo(target, target.Handles, Chained(emission));
    }

    private static void WriteFaults(IlTarget target, EngineEmission emission)
    {
        var description = emission.Description;
        if (!description.Set.Needs(Requirement.Faults)) return;

        var chosen = description.Of(Requirement.Faults);
        if (FormCatalog.ProviderOf(chosen) is not IFaultsForm form) return;

        var seal = form.HostSeal(chosen.Parameters);
        var chains = description.Set.Faults;
        List<(long Carrier, string Thrown)> deepestFirst =
        [
            .. Enumerable.Range(0, chains.Count)
                .Where(name => name != chains.Root && chains.Thrown(name) is not null)
                .OrderByDescending(name => chains.Chain(name).Count)
                .Select(name => (form.GetCarrier(name, chosen.Parameters) ^ seal, chains.Thrown(name)!))
        ];
        FaultCarrier.SupplyTo(target, deepestFirst, form.GetCarrier(chains.Root, chosen.Parameters) ^ seal);
    }

    private static IReadOnlyList<(long Carrier, string Thrown)> Chained(EngineEmission emission)
    {
        var description = emission.Description;
        if (!description.Set.Needs(Requirement.Faults)) return [];

        var chosen = description.Of(Requirement.Faults);
        if (FormCatalog.ProviderOf(chosen) is not IFaultsForm form) return [];

        var chains = ReachableFaults.ChainsOf(chosen.Parameters);
        var seal = form.HostSeal(chosen.Parameters);
        List<(long Carrier, string Thrown)> made = [];
        for (var name = 0; name < chains.Count; name++)
            if (chains.Thrown(name) is { } thrown)
                made.Add((form.GetCarrier(name, chosen.Parameters) ^ seal, thrown));

        return made;
    }

    private static void Stopped(IlTarget target, EngineEmission emission)
    {
        if (!emission.Description.Set.Needs(Requirement.Suspension)) return;

        FakeFrame.SupplyTo(target, target.Handles);
    }

    private static IReadOnlySet<MethodDefinition> StoreRoutines(
        EngineBuild build, IlTarget target, FormDescription description)
    {
        HashSet<MethodDefinition> kept = new(ReferenceEqualityComparer.Instance);
        if (!description.Set.Needs(Requirement.Store)) return kept;

        foreach (var access in build.Api(Requirement.Store).EntriesFor(StoredClasses.AddressableLocations))
        {
            kept.Add(target.Expose(access));
            if (StorePorts.Behind(access) is not { } ports) continue;

            foreach (var routine in ports.Routines) kept.Add(target.Expose(routine));
        }

        return kept;
    }

    private static IReadOnlyDictionary<int, IMethodDescriptor> Published(IlTarget target, ProgramDriveTally drive)
    {
        Dictionary<int, IMethodDescriptor> published = [];
        foreach (var (program, entry) in drive.Entries) published[program] = target.Entered(entry);

        return published;
    }

    private ProgramDriveTally Driven(EngineBuild build, EngineEmission emission, KeyWords? words)
    {
        var drive = new ProgramDriveTally();
        new ProgramDriver(build, _catalog, drive, emission, words).Drive(emission.Programs);

        return drive;
    }

    private static void OptimizeAtOnce(IReadOnlyList<TypeDefinition> declared)
    {
        foreach (var method in declared.SelectMany(type => type.Methods))
            if (method.CilMethodBody is not null)
                method.ImplAttributes |= MethodImplAttributes.AggressiveOptimization;
    }

    private static IReadOnlyCollection<string> PrimitivesFor(RequirementSet set, bool stages)
    {
        List<string> keeping = [];
        if (set.Needs(Requirement.Seed)) keeping.Add(AlgorithmPrimitives.KeyedDigest);

        if (!stages) return keeping;

        keeping.Add(AlgorithmPrimitives.KeyedMask);
        keeping.Add(AlgorithmPrimitives.DerivedKey);

        return keeping;
    }

    private static int Counted(IEnumerable<TypeDefinition> types)
    {
        var counted = 0;
        foreach (var type in types) counted += 1 + Counted(type.NestedTypes);

        return counted;
    }

    private static string Named(ulong naming, NameGenerator generator)
    {
        return generator.Of(new WordStream(naming, Holding).Next());
    }

    private Dictionary<Requirement, IReadOnlyList<EngineApi>> EmitEveryReader(
        IEngineTarget target, EngineBuild build, FormDescription description, bool stages)
    {
        Dictionary<Requirement, IReadOnlyList<EngineApi>> published = new();
        foreach (var requirement in FormDependencies.Order)
        {
            if (!description.Set.Needs(requirement)) continue;
            if (requirement == Requirement.Readiness && !stages) continue;

            var chosen = description.Of(requirement);
            var provider = Serving(chosen);
            List<EngineApi> family = [];
            target.Serving(requirement);

            if (!chosen.EmitsPerSlot)
            {
                build.Emitting(requirement);
                provider.EmitReader(target, build, chosen.Parameters);
                family.Add(build.Api(requirement));
            }
            else
            {
                for (var slot = 0; slot < build.Run.Count; slot++)
                {
                    build.Emitting(requirement, slot);
                    provider.EmitReader(target, build, chosen.Parameters);
                    family.Add(build.Api(requirement, slot));
                }
            }

            if (!build.Published(requirement))
                throw new EmissionException(
                    $"The {requirement} form '{chosen.Form}' emitted its reader but published no API for every slot of "
                    + "the run. Nothing above it reaches one.");

            published[requirement] = family;
        }

        target.Serving(null);

        return published;
    }

    private static IsolationShape? Isolating(FormDescription description)
    {
        if (!description.Set.Needs(Requirement.Isolation)) return null;

        var chosen = description.Of(Requirement.Isolation);

        return FormCatalog.ProviderOf(chosen) is IIsolationForm form
            ? form.Shape(chosen.Parameters)
            : throw new EmissionException(
                $"This draw chose Isolation as '{chosen.Form}' and no form of that name isolates an entry.");
    }

    private UsedEntries? DeclareEveryHostCall(IlTarget target, EngineEmission emission)
    {
        var description = emission.Description;
        if (!description.Set.Needs(Requirement.Boundary)) return null;

        var chosen = description.Of(Requirement.Boundary);
        if (Serving(chosen) is not IBoundaryForm form)
            throw new EmissionException(
                $"This draw chose Boundary as '{chosen.Form}' and no form of that name exists.");

        return UsedEntries.Declared(target, emission, form, chosen.Parameters);
    }

    private IFormProvider Serving(FormChoice chosen)
    {
        return _catalog.Find(chosen.Requirement, chosen.Form)
            ?? throw new EmissionException(
                $"This draw chose {chosen.Requirement} as '{chosen.Form}' and no provider implements that form.");
    }
}
