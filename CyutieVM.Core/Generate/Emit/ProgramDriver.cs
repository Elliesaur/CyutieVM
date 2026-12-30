using AsmResolver.DotNet;
using CyutieVM.Core.Generate.Emit.Analysis;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Emit.Masked;
using CyutieVM.Core.Generate.Emit.Memory;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Lift;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Providers.Boundary;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Providers.Program;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Walks a meaning program and writes every operation through the form for its effect.</summary>
internal sealed partial class ProgramDriver : IOperationSink
{
    private const string AddressableLocations = "addressable-locations";
    private const string PreRelatedLocations = "holds-a-related-word";
    private const string ActivationRecords = "activation-records";
    private const string ActivationValues = "activation-values";
    private const string FaultReachable = "fault-reachable";
    private const string ConvertsValues = "crosses-values";
    private const string HostServices = "host-services";
    private const string DistinguishesReferences = "distinguishes-references";
    private const string StagesRegions = "stages-regions";
    private const string Resumable = "resumable";
    private const string Redirectable = "redirectable";
    private const string StoresPosition = "holds-a-position";
    private const string RecoversOperations = "recovers-operations";
    private const string ReachesSeed = "reaches-blake2s";

    private const string OpensDerivedKeys = "opens-derived-keys";

    private const string EnteredThrough = "programEntered";

    private const ulong Dispatching = 0x50_52_4F_47_44_49_53_50UL;

    private const ulong Walking = 0x57_41_4C_4B_44_49_53_50UL;

    private const string MaterialRoutine = "programMaterial";

    private const string MaterialFlag = "programMaterialLaid";

    private const string MemoryRoutine = "programMemory";

    private const string MemoryFlag = "programMemoryLaid";

    private const string ProgramWalked = "programWalk";

    private const string ProgramStepped = "programStep";

    private const string ProgramNesting = "programNesting";

    private const string ProgramNested = "programNested";
    private const string ProgramDeepest = "programDeepest";

    private const string ProgramFloor = "programFloor";

    /// <summary>
    /// The number of programs a walk allows beyond the declared nesting. The walk of a resumption enters them.
    /// </summary>
    internal const int NestedBeyond = 16;

    private const string ProgramBounced = "programBounced";

    private const string ProgramBouncedTo = "programBouncedTo";

    private const string ProgramReturned = "programReturned";

    private const string ProgramPath = "programPath";
    private const string ProgramPathReturn = "programPathReturn";

    private const ulong Pathing = 0x50_41_54_48_42_4C_4B_53UL;

    private const string ActivationStoredOn = "activationStoredOn";

    private const string ActivationStoppedIn = "activationStoppedIn";

    private const string ActivationEmptying = "activationEmptying";

    private const string ActivationUneven = "activationUneven";

    private const long MostUneven = 3;

    private const long UnevenStep = 6364136223846793005;

    private const long UnevenAdd = 1442695040888963407;

    private const string StringsRoutine = "programStrings";

    private const string SignRoutine = "programSign";

    private const string HeapRoutine = "programHeap";

    private const string FaultStored = "faultCarrierNamed";

    private const long MinusOne = -1;

    private const int Threaded = 0;

    private static readonly MeaningType SignedWord = new(64, true, false, false);

    private readonly EngineBuild _build;
    private readonly FormCatalog _catalog;
    private readonly ProgramDriveTally _tally;
    private readonly HostPrograms _reached;
    private readonly IReadOnlyList<PooledText> _literals;
    private readonly IReadOnlyList<PooledRun> _runs;
    private readonly IReadOnlyDictionary<string, IMethodDescriptor> _resolved;
    private readonly IReadOnlyDictionary<string, string> _provided;
    private readonly Dictionary<string, ApiMethod> _taken = new(StringComparer.Ordinal);
    private readonly SignRun? _sign;
    private readonly HeapRange? _heap;

    private readonly bool _tracing;

    private readonly bool _collects;

    private readonly bool _tells;
    private readonly ulong _seed;
    private SeedWords? _recovered;
    private readonly Dictionary<int, MeaningProgram> _programs = [];
    private readonly Dictionary<long, long> _pooled = [];
    private readonly List<ApiMethod> _fillers = [];
    private readonly KeyWords? _words;
    private readonly List<(int Program, long At, ApiMethod Runs)> _routines = [];
    private readonly List<(long At, ApiMethod Runs)> _positionRoutines = [];
    private readonly Dictionary<int, BlockPaths> _plans = [];
    private readonly Dictionary<(int Program, long Number), int> _blockNumbers = [];

    private readonly HashSet<ApiMethod> _takesPosition = [];

    private readonly HashSet<int> _blockStarts = [];

    private readonly Dictionary<(int Program, int Region), CatchReceiver> _regionReceivers = [];

    private readonly Dictionary<int, long> _frames = [];

    private MeaningValue? _savedTop;

    private readonly Dictionary<(int Program, int Handler), CatchReceiver> _handlerReceivers = [];

    private ProgramLayout _layout = ProgramLayout.None;
    private readonly List<(int Program, int Inputs, int Values)> _stopping = [];

    private ApiMethod? _material;
    private ApiMethod? _traces;
    private ApiMethod? _walks;
    private ApiMethod? _steps;
    private ApiState? _nesting;
    private ApiState? _nested;
    private ApiState? _deepest;
    private ApiState? _walkFloor;
    private int _nestedLive;
    private ApiState? _bounced;
    private ApiState? _bouncedTo;
    private ApiState? _returned;
    private ApiState? _pathCell;
    private ApiState? _pathReturn;
    private BlockPaths? _paths;
    private readonly Dictionary<int, int[]> _depths = [];
    private IReadOnlySet<int> _repeats = new HashSet<int>();
    private ApiState? _memoryProgress;
    private ApiState? _materialFlag;
    private ApiMethod? _memoryRoutine;
    private ApiState? _memoryFlag;
    private ApiMethod? _openSide;
    private ApiMethod? _fakeFrame;
    private ApiState? _carriedOn;
    private ApiState? _stoppedIn;
    private ApiState? _emptying;
    private ApiState? _uneven;
    private ApiMethod? _returnsAsObject;
    private PlacementRoutines? _placements;
    private RecordClasses _classes = RecordClasses.Fixed;
    private ProgramForms? _forms;
    private ApiMethod? _object;
    private ApiMethod? _carrier;
    private ApiMethod? _carried;
    private MeaningProgram? _writing;
    private IReadOnlyList<CatchReceiver> _receivers = [];
    private MaskStream? _masks;
    private readonly IReadOnlySet<long>? _numbersBelow;
    private readonly IReadOnlySet<MeaningValue> _steering;
    private CarryRoutines? _carries;
    private IReadOnlyDictionary<MeaningValue, ValueCode> _codes = new Dictionary<MeaningValue, ValueCode>();
    private bool _names;
    private int _at;
    private int _regionsStated;
    private int _refusals;
    private IReadOnlyDictionary<MeaningValue, ValuePlacement> _valuePlacements =
        new Dictionary<MeaningValue, ValuePlacement>();

    public ProgramDriver(
        EngineBuild build, FormCatalog catalog, ProgramDriveTally tally, EngineEmission emission, KeyWords? words)
    {
        _build = build;
        _catalog = catalog;
        _tally = tally;
        _reached = emission.Reached;
        _literals = emission.Literals;
        _runs = emission.Runs;
        _resolved = emission.Resolved;
        _provided = emission.HostCalls;
        _sign = emission.Sign;
        _heap = emission.Heap;
        _tracing = emission.Traces;
        _collects = emission.Collects;
        _tells = emission.Dissolved.HolderTypes.GetOrdinal is not null;
        _seed = emission.Seed;
        _numbersBelow = emission.NumbersBelow;
        _steering = _numbersBelow is null
            ? SteeringValues.Of(emission.Programs, emission.TypeTags)
            : new HashSet<MeaningValue>();
        _locked = emission.LockedPrograms;
        _executes = emission.Executed;
        _execution = emission.Execution;
        _words = words;
    }

    private ProgramForms Forms => _forms
                                  ?? throw new EmissionException(
                                      $"The Program form '{_build.Description.Of(Requirement.Program).Form}' is "
                                      + "implemented by no provider that writes one and no program is written.");

    /// <summary>Writes every lifted program at the position that invocations refer to it by.</summary>
    public void Drive(IReadOnlyList<MeaningProgram> programs)
    {
        List<int> order = [];
        foreach (var program in programs)
        {
            if (!_programs.ContainsKey(program.Id)) order.Add(program.Id);

            _programs[program.Id] = program;
        }

        _layout = ProgramLayout.Of(_programs.Values);
        _repeats = LoopDepths.Repeated(_programs.Values);
        _forms = ProgramForms.Of(_build.Description, _catalog, _programs.Keys, _repeats, _build.Variant.Seed);
        _classes = RecordClasses.Of(Forms.Engine.Parameters);
        _traces = EngineTrace.Declare(_build.Target, _tracing);
        _material = _build.Target.DeclareRoutine(MaterialRoutine, null, []);
        _materialFlag = _build.Target.DeclareState(MaterialFlag, WordMasks.Word);
        _walks = _build.Target.DeclareRoutine(ProgramWalked, null, [WordMasks.Word]);
        _steps = _build.Target.DeclareRoutine(ProgramStepped, null, [WordMasks.Word]);
        _nestedLive = WalkNesting();
        _nesting = _build.Target.DeclareExtent(ProgramNesting, WordMasks.Word, _nestedLive);
        _nested = _build.Target.DeclareState(ProgramNested, WordMasks.Word);
        _deepest = _build.Target.DeclareState(ProgramDeepest, WordMasks.Word);
        _walkFloor = Providers.Activation.CallProtocols.Of(_build.Description.Of(Requirement.Activation).Parameters)
                     is CallProtocol.Tail
            ? _build.Target.DeclareState(ProgramFloor, WordMasks.Word)
            : null;
        _build.Target.BoundRun(_nesting, _deepest);
        _tally.Nesting(_nested, _deepest);
        _bounced = _build.Target.DeclareState(ProgramBounced, WordMasks.Word);
        _bouncedTo = _build.Target.DeclareState(ProgramBouncedTo, WordMasks.Word);
        _returned = _build.Target.DeclareState(ProgramReturned, WordMasks.Word);
        _pathCell = _build.Target.Keys is not null
            ? _build.Target.DeclareState(ProgramPath, WordMasks.Word)
            : null;

        _pathReturn = _pathCell is not null
            ? _build.Target.DeclareExtent(ProgramPathReturn, WordMasks.Word, _nestedLive)
            : null;

        if (_pathReturn is not null) _build.Target.BoundRun(_pathReturn, _deepest);

        _memoryProgress = _build.Description.Set.Needs(Requirement.Store)
            ? MemoryClear.Declare(_build.Target)
            : null;

        if (_build.Target.Isolates) DeclareIsolation();

        _fakeFrame = _build.Description.Set.Needs(Requirement.Suspension)
            ? FakeFrame.Declare(_build.Target)
            : null;

        _carriedOn = _build.Description.Set.Needs(Requirement.Suspension)
            ? _build.Target.DeclareState(ActivationStoredOn, WordMasks.Word)
            : null;

        _uneven = RunKeyed() is not null ? _build.Target.DeclareState(ActivationUneven, WordMasks.Word) : null;
        _emptying = _collects || _uneven is not null
            ? _build.Target.DeclareState(ActivationEmptying, WordMasks.Word)
            : null;

        _stoppedIn = _build.Description.Set.Needs(Requirement.Suspension)
            ? _build.Target.DeclareState(ActivationStoppedIn, WordMasks.Word)
            : null;

        _returnsAsObject = _build.Description.Set.Needs(Requirement.Suspension)
            ? ActivationResult.Declare(_build.Target)
            : null;

        _masks = _build.Target is IlTarget { SplitsValues: true } ? new MaskStream(_build.Target, _seed) : null;
        _carries = _masks is null ? null : CarryRoutines.Write(_build.Target);
        _names = Forms.Engine.Form.NamesOperations(Forms.Engine.Parameters);
        Resolves();
        WriteMemory();
        WriteHeapRoutine();
        WriteSignRoutine();
        WriteStringsRoutine();
        WriteLocking();
        _words?.WriteStore(_build.Target, Related());
        if (_pathCell is not null && _build.Target.Keys is { } keyed)
            PathChecks.Run(keyed, _build.Variant.Seed);
        if (_words is not null)
        {
            var laid = Family(Requirement.Store, AddressableLocations, null)[StoreRoutines.Write];
            _words.WriteMoves(_build.Target, (position, word) => WriteStore(laid, LifetimeClass.Constant, position, word));
        }

        WriteFaultStore();
        _tally.Reaches(_reached.Programs);
        CollectReceivers();
        Searching();
        Executes();
        foreach (var position in order) DriveProgram(_programs[position]);
        WriteExecution();
        WriteMaterialRoutine();
        WriteSearchRoutine();
        WriteWalks();
        Shape();
    }

    private void Resolves()
    {
        if (!_names && _executes.Count == 0) return;

        var access = Family(Requirement.Store, AddressableLocations, null);
        var carried = StoreSite.UseStored(access, "placement routines");
        var values = Family(Requirement.Activation, ActivationValues, null);
        var sites = _programs.Values.Sum(program => program.Operations.Count);
        _placements = PlacementRoutines.Declare(
            _build.Target,
            new PlacementAccess(
                carried[StoreRoutines.Read],
                carried[StoreRoutines.Write],
                access[StoreRoutines.Write],
                values[ActivationValueRoutines.Read],
                values[ActivationValueRoutines.Address],
                values[ActivationValueRoutines.Write]),
            _classes,
            _build.Variant.Seed,
            _executes.Count > 0,
            _build.Variant.Run.Count,
            sites,
            _names ? slot => Family(Requirement.Program, RecoversOperations, slot) : null);
    }

    private void WriteMaterialRoutine()
    {
        var laying = _material
                     ?? throw new EmissionException(
                         "No routine was declared for the material and nothing writes it.");

        var already = _materialFlag
                      ?? throw new EmissionException(
                          "No location was declared for the material and a second entry writes it again.");

        _build.Target.Begin(laying);

        // An isolated build fills the material behind the guard from the entry. A second entry that arrives during the
        // fill waits for it.
        if (_build.Target.Isolates)
        {
            foreach (var filler in _fillers) _build.Target.Call(filler, []);

            _build.Target.Return(null);
            _build.Target.End();

            return;
        }

        var laid = _build.Target.Label();
        _build.Target.GoToWhen(_build.Target.Read(already), true, laid);
        _build.Target.Write(already, _build.Target.Constant(WordMasks.Word, 1));
        foreach (var filler in _fillers) _build.Target.Call(filler, []);

        _build.Target.Mark(laid);
        _build.Target.Return(null);
        _build.Target.End();
    }

    private void DeclareIsolation()
    {
        _openSide = _build.Target.DeclareHostCall(ActivationBlocks.OpenSideName, null, []);
        if (_memoryProgress is null) return;

        _memoryRoutine = _build.Target.DeclareRoutine(MemoryRoutine, null, []);
        _memoryFlag = _build.Target.DeclareState(MemoryFlag, WordMasks.Word);
    }

    private void WriteMemory()
    {
        if (_memoryRoutine is null) return;

        _build.Target.Begin(_memoryRoutine);
        WriteMemoryRoutine();
        _build.Target.Return(null);
        _build.Target.End();
    }

    public void Write(int position)
    {
        var program = _writing
                      ?? throw new EmissionException(
                          "No program is being written and no operation of one is placed anywhere.");

        if (position < 0 || position >= program.Operations.Count)
            throw new EmissionException(
                $"Operation {position} is not one of the {program.Operations.Count} this program declares.");

        var operation = program.Operations[position];
        if (_build.Target is IlTarget { OpenRoutine: { } routine })
            _tally.RecordRoutine(routine, IsRepeated(program, position));

        try
        {
            _at = position;
            TakeStep(position);
            _inFilter = operation.Filtering;
            Trace(EngineTrace.Operation, EngineTrace.Current(program.Id, position, operation.Effect));
            Lands(position);
            if (position > 0 && program.Operations[position - 1].Effect is MeaningEffect.Invoke)
                WriteResume(program.Operations[position - 1], position - 1);

            Recovers(operation, position);
            if (operation.Effect is MeaningEffect.Raise)
            {
                WriteGuard(operation, position);
            }
            else
            {
                WriteOperation(operation, position);
                WriteUnlock(operation);
                Forward(operation, position, WriteRedirect(operation, position));
            }

            FinishStep();
            _tally.RecordOperation(operation.Effect);
        }
        catch (Exception refused) when (refused is EmissionException or FormCompositionException
                                           or InvalidOperationException or NotSupportedException
                                           or KeyNotFoundException or ArgumentException)
        {
            _refusals++;
            _tally.RecordRefusal(
                $"{_reached.OfProgram(program.Id)}: it has {operation.Effect} that no surface writes: "
                + refused.Message);
        }
    }

    /// <summary>Returns whether an operation may run more than once per entry from the host.</summary>
    private bool IsRepeated(MeaningProgram program, int position)
    {
        return _repeats.Contains(program.Id) || _executes.Contains(program.Id) || Depths(program)[position] > 0;
    }

    private int[] Depths(MeaningProgram program)
    {
        if (!_depths.TryGetValue(program.Id, out var depths))
        {
            depths = LoopDepths.Of(program);
            _depths[program.Id] = depths;
        }

        return depths;
    }

    public PathedArms? ReadPath(IEngineTarget target, IEnumerable<(long Number, int Start)> blocks)
    {
        if (_writing is null || _paths is null) return null;

        var held = blocks.ToList();
        foreach (var (number, start) in held) _blockNumbers[(_writing.Id, number)] = start;

        return _paths.Armed(target, held);
    }

    private void Lands(int position)
    {
        if (!_names) return;

        PutsControlAt(position);
    }

    private void Forward(MeaningOp operation, int position, MeaningValue? reached)
    {
        if (operation.Effect is MeaningEffect.Return or MeaningEffect.Raise) return;

        var successors = operation.Control.Successors;
        if (successors.Count > 0 && successors[^1].Condition is null) return;
        if (!_blockStarts.Contains(position + 1)) return;

        if (reached is null)
        {
            PutsPath(position, position + 1, null);
            PutsControlAt(position + 1);

            return;
        }

        var chosen = _build.Description.Of(Requirement.Control);
        var slot = _build.Variant.SlotOf(position);
        var none = Otherwise(reached);
        PutsPath(position, position + 1, none);
        Serving<IControlForm>(Requirement.Control).WriteGoToWhen(
            Family(Requirement.Control, Redirectable, slot)[RedirectionRoutines.GoToWhen],
            none,
            PositionOf(position),
            PositionOf(position + 1),
            KeysOf(slot),
            _build.Target,
            chosen.Parameters);
    }

    private void PutsControlAt(int position)
    {
        _build.Target.Call(
            Family(Requirement.Control, StoresPosition, Threaded)[PositionRoutines.Land],
            [_build.Target.Constant(WordMasks.Word, PositionOf(position))]);
    }

    private void Recovers(MeaningOp operation, int position)
    {
        var writing = FormOfWriting();
        writing.Form.WriteRecovers(
            Family(Requirement.Program, RecoversOperations, _build.Variant.SlotOf(position)),
            PositionOf(position),
            operation,
            _build.Variant,
            position,
            _build.Target,
            writing.Parameters);
    }

    public void ReadInputs()
    {
        var program = _writing
                      ?? throw new EmissionException(
                          "No program is being written and no input of one is read back.");

        var chosen = _build.Description.Of(Requirement.Activation);
        var form = Serving<IActivationForm>(Requirement.Activation);
        var records = Family(Requirement.Activation, ActivationRecords, null);
        List<(MeaningValue Parameter, MeaningValue Word)> taken = [];
        for (var position = 0; position < program.Parameters.Count; position++)
        {
            try
            {
                var word = form.WriteTake(
                    records[ActivationRoutines.TakeInput],
                    Family(Requirement.Store, AddressableLocations, null),
                    NameOf(program.Id),
                    position,
                    _build.Target,
                    chosen.Parameters);

                // With no collection and no run keying each input is resolved as it is read. Otherwise all inputs are
                // read before the record is written and resolved after it. The record holds their homes.
                if (_collects || _uneven is not null)
                {
                    taken.Add((program.Parameters[position], word));

                    continue;
                }

                Assign(program.Parameters[position], word);
                _tally.RecordInputRead();
            }
            catch (Exception refused) when (refused is EmissionException or FormCompositionException
                                               or InvalidOperationException or NotSupportedException
                                               or KeyNotFoundException or ArgumentException)
            {
                RecordMissingInput(program, refused);
            }
        }

        if (!_collects && _uneven is null) return;

        // Emptying on entry covers every activation and an unwind cannot undo it. The collector reads only running
        // records and sees a left over one again only after an entry has emptied it.
        if (RunningRecord(program) is { } running)
        {
            if (_collects) Empty(running);
            Uneven(running);
        }

        foreach (var (parameter, word) in taken)
        {
            try
            {
                Assign(parameter, word);
                _tally.RecordInputRead();
            }
            catch (Exception refused) when (refused is EmissionException or FormCompositionException
                                               or InvalidOperationException or NotSupportedException
                                               or KeyNotFoundException or ArgumentException)
            {
                RecordMissingInput(program, refused);
            }
        }
    }

    private void RecordMissingInput(MeaningProgram program, Exception refused)
    {
        _refusals++;
        _tally.RecordRefusal(
            $"{_reached.OfProgram(program.Id)}: it has an input read back by nothing: " + refused.Message);
    }

    private void Empty((ApiMethod Puts, MeaningValue Lifetime, MeaningValue Begins, long Fields, long Extent) running)
    {
        var emptying = _emptying ?? throw new EmissionException("No location was declared for a record emptied.");
        var target = _build.Target;
        var next = target.Label();
        var done = target.Label();
        target.Write(emptying, NextNumber(running.Fields));
        target.Mark(next);
        var at = target.Read(emptying);
        target.GoToWhen(target.Compare(MeaningRelation.Less, at, NextNumber(running.Extent)), false, done);
        StoreSite.Write(
            target, running.Puts, running.Lifetime, WordMasks.Sum(target, running.Begins, at), NextNumber(0));
        target.Write(emptying, WordMasks.Sum(target, at, NextNumber(1)));
        target.GoTo(next);
        target.Mark(done);
    }

    private (ApiMethod Puts, MeaningValue Lifetime, MeaningValue Begins, long Fields, long Extent)? RunningRecord(
        MeaningProgram program)
    {
        var chosen = _build.Description.Of(Requirement.Activation);
        var form = Serving<IActivationForm>(Requirement.Activation);
        var running = form.RunningRecordOf(chosen.Parameters);
        var extent = form.ExtentOf(program, chosen.Parameters);
        if (running.Fields >= extent) return null;

        var access = Family(Requirement.Store, AddressableLocations, null);
        var target = _build.Target;
        var lifetime = NextNumber(StoredClasses.Ordinal(running.Lifetime));

        MeaningValue word;
        if (running.RecordAt is { } heldAt)
        {
            word = StoreSite.Read(target, access[StoreRoutines.Read], lifetime, NextNumber(heldAt));
        }
        else
        {
            var held = target.States.FirstOrDefault(
                           state => string.Equals(state.Name, running.RecordIn, StringComparison.Ordinal))
                       ?? throw new EmissionException(
                           $"The Activation form keeps its running record in '{running.RecordIn}' but this target "
                           + "contains nothing by that name.");
            word = target.Read(held);
        }

        return (
            access[StoreRoutines.Write],
            lifetime,
            WordMasks.Sum(target, word, NextNumber(running.Origin)),
            running.Fields,
            extent);
    }

    private long? RunKeyed()
    {
        if (!_build.Target.IsRunKeyed || !_build.Description.Set.Needs(Requirement.Masking)) return null;

        var chosen = _build.Description.Of(Requirement.Masking);
        var slots = MaskingSites.MaskingOf(_build.Description).RunKeyedSlots(chosen.Parameters);

        return slots.Count > 0 ? slots[0] : null;
    }

    private void Uneven((ApiMethod Puts, MeaningValue Lifetime, MeaningValue Begins, long Fields, long Extent) running)
    {
        if (_uneven is not { } uneven || _emptying is not { } emptying) return;

        var mask = MostUneven;
        while (mask > 0 && mask >= running.Extent - running.Fields) mask >>= 1;
        if (mask == 0) return;

        var target = _build.Target;
        var framed = target.Compute(MeaningEffect.Xor, WordMasks.Word, [target.Read(uneven), target.FrameWord()]);
        var stepped = WordMasks.Sum(
            target, target.Compute(MeaningEffect.Multiply, WordMasks.Word, [framed, NextNumber(UnevenStep)]),
            NextNumber(UnevenAdd));
        target.Write(uneven, stepped);
        var count = WordMasks.Both(
            target, target.Compute(MeaningEffect.ShiftRight, WordMasks.Word, [stepped, NextNumber(58)]), NextNumber(mask));

        var next = target.Label();
        var done = target.Label();
        target.Write(emptying, NextNumber(0));
        target.Mark(next);
        var at = target.Read(emptying);
        target.GoToWhen(target.Compare(MeaningRelation.Less, at, count), false, done);
        StoreSite.Write(
            target,
            running.Puts,
            running.Lifetime,
            WordMasks.Sum(target, running.Begins, WordMasks.Sum(target, at, NextNumber(running.Fields))),
            NextNumber(0));
        target.Write(emptying, WordMasks.Sum(target, at, NextNumber(1)));
        target.GoTo(next);
        target.Mark(done);
    }

    public void RegisterRoutine(long position, ApiMethod runs)
    {
        if (_writing is null)
            throw new EmissionException(
                "No program is being written and no routine of one is placed at a position.");

        foreach (var (held, _) in _positionRoutines)
            if (held == position)
                throw new EmissionException(
                    $"Two routines of this program are at position {position}. The walk reaches one of them and a "
                    + "landing on the other runs it again.");

        _positionRoutines.Add((position, runs));
    }

    /// <summary>Registers a routine for a set of positions. It takes the current position.</summary>
    public void RegisterPositionRoutine(IReadOnlyCollection<long> positions, ApiMethod runs)
    {
        if (positions.Count == 0)
            throw new EmissionException(
                $"{runs} is given as current positions of this program and is placed none of them.");

        if (runs.Parameters.Count != 1)
            throw new EmissionException(
                $"{runs} is given as taking the position control is at but it takes {runs.Parameters.Count} values.");

        foreach (var position in positions) RegisterRoutine(position, runs);

        _takesPosition.Add(runs);
    }

    public HostPlacement Placement(MeaningValue value)
    {
        if (value.Program is { } names)
            return new HostPlacement(_classes.Immediate, NameOf(names));

        if (value.Addressed is { } pointed)
            return new HostPlacement(_classes.Addressable, pointed);

        if (value.Pooled)
            return _pooled.TryGetValue(value.Bits, out var pooled)
                ? new HostPlacement(StoredClasses.Ordinal(LifetimeClass.Constant), pooled)
                : throw new EmissionException(
                    "This value names a string of this build's own but the engine writes none. No location contains "
                    + "what the host made of it.");

        if (LockedKeyAt(value) is { } sealedAt)
            return new HostPlacement(StoredClasses.Ordinal(LifetimeClass.Constant), sealedAt);

        if (value.Lifetime is LifetimeClass.Constant)
            return new HostPlacement(_classes.Immediate, value.Bits);

        if (!_valuePlacements.TryGetValue(value, out var placement))
            throw new EmissionException(
                $"Value {value.Id} was never placed and nothing reads the value holding it.");

        return new HostPlacement(
            StoredClasses.Ordinal(value.Lifetime), unchecked((long)placement.Word()));
    }

    private void WriteHeapRoutine()
    {
        if (_heap is not { } heap) return;

        var laying = _build.Target.DeclareRoutine(HeapRoutine, null, []);
        try
        {
            var related = Related();
            _build.Target.Begin(laying);
            related.Put(_build.Target, LifetimeClass.Dynamic, heap.CursorAt, heap.Cursor);
            related.Put(_build.Target, LifetimeClass.Dynamic, heap.LimitAt, heap.Limit);
            _build.Target.Return(null);
            _build.Target.End();
        }
        catch (Exception refused) when (refused is EmissionException or FormCompositionException
                                           or InvalidOperationException or NotSupportedException
                                           or KeyNotFoundException or ArgumentException)
        {
            _build.Target.Withdraw(laying);
            _tally.Declined(
                "the heap every allocation bumps is opened by nothing and the first allocation of a program writes "
                + "outside the locations this engine contains: " + refused.Message);

            return;
        }

        _fillers.Add(laying);
    }

    private void WriteSignRoutine()
    {
        if (_sign is not { } sign) return;

        var laying = _build.Target.DeclareRoutine(SignRoutine, null, []);
        try
        {
            var puts = Family(Requirement.Store, AddressableLocations, null)[StoreRoutines.Write];
            _build.Target.Begin(laying);
            WriteStore(
                puts,
                LifetimeClass.Dynamic,
                sign.Run,
                _build.Target.Compute(
                    MeaningEffect.Subtract,
                    WordMasks.Word,
                    [Wrote(sign), NextNumber(1)]));

            _build.Target.Return(null);
            _build.Target.End();
        }
        catch (Exception refused) when (refused is EmissionException or FormCompositionException
                                           or InvalidOperationException or NotSupportedException
                                           or KeyNotFoundException or ArgumentException)
        {
            _build.Target.Withdraw(laying);
            _tally.Declined(
                "the sign a negative number is written with is written by nothing and every decimal length a program "
                + "computes is short by it: " + refused.Message);

            return;
        }

        _fillers.Add(laying);
        _tally.Signs();
    }

    private MeaningValue Wrote(SignRun sign)
    {
        var chosen = _build.Description.Of(Requirement.Boundary);
        var slot = _build.Variant.SlotOf(0);
        var hostCall = new MeaningOp
        {
            Effect = MeaningEffect.Cross,
            HostCall = Boundaries.WritesNumber,
            Operands =
            [
                NextNumber(MinusOne),
                NextNumber(sign.Array),
                NextNumber(sign.Array),
                NextNumber(0)
            ],
            Result = NextNumber(0)
        };

        return Serving<IBoundaryForm>(Requirement.Boundary).WriteCross(
                   Family(Requirement.Boundary, ConvertsValues, slot),
                   Family(Requirement.Boundary, HostServices, slot),
                   hostCall,
                   CrossedWords.Of(hostCall),
                   _build.Target,
                   chosen.Parameters,
                   _build.Description.Set)
               ?? throw new EmissionException(
                   "Writing a number returns where its characters end and the host call returned nothing.");
    }

    private void WriteStringsRoutine()
    {
        if (_literals.Count == 0 && _runs.Count == 0) return;

        var laying = _build.Target.DeclareRoutine(StringsRoutine, null, []);
        try
        {
            var puts = Family(Requirement.Store, AddressableLocations, null)[StoreRoutines.Write];
            var related = Related();
            var constants = Constants();
            _build.Target.Begin(laying);

            for (var at = 0; at < _literals.Count; at++)
            {
                var text = _literals[at];
                var held = constants - 1 - at;
                related.PutRun(_build.Target, LifetimeClass.Dynamic, text.Run, [text.Text.Length]);
                if (text.Text.Length > 0)
                    related.PutRun(
                        _build.Target, LifetimeClass.Dynamic, text.Characters, [.. text.Text.Select(letter => (long)letter)]);

                WriteStore(puts, LifetimeClass.Constant, held, PassText(text));
                _pooled[text.Reference] = held;
            }

            foreach (var run in _runs)
                related.PutRun(_build.Target, LifetimeClass.Dynamic, run.Position, run.Cells);

            _build.Target.Return(null);
            _build.Target.End();
        }
        catch (Exception refused) when (refused is EmissionException or FormCompositionException
                                           or InvalidOperationException or NotSupportedException
                                           or KeyNotFoundException or ArgumentException)
        {
            _build.Target.Withdraw(laying);
            _pooled.Clear();
            _tally.Declined(
                $"the {_literals.Count} strings and {_runs.Count} runs of cells this build's programs name are "
                + $"written by nothing: {refused.Message}");

            return;
        }

        _fillers.Add(laying);
        _tally.Pooled(_literals.Count);
    }

    private HostWords Related()
    {
        return HostWords.Over(
            _build.Description,
            _build.Api(Requirement.Store).GetStates(PreRelatedLocations),
            _seed);
    }

    private void WriteStore(ApiMethod puts, LifetimeClass lifetime, long position, MeaningValue word)
    {
        StoreSite.Write(
            _build.Target,
            puts,
            _build.Target.Constant(WordMasks.Word, StoredClasses.Ordinal(lifetime)),
            _build.Target.Constant(WordMasks.Word, position),
            word);
    }

    private MeaningValue NextNumber(long word)
    {
        return _build.Target.Constant(WordMasks.Word, word);
    }

    private MeaningValue PassText(PooledText text)
    {
        var chosen = _build.Description.Of(Requirement.Boundary);
        var slot = _build.Variant.SlotOf(0);
        var hostCall = new MeaningOp
        {
            Effect = MeaningEffect.Cross,
            HostCall = Boundaries.TextOut,
            Operands =
            [
                _build.Target.Constant(WordMasks.Word, text.Characters),
                _build.Target.Constant(WordMasks.Word, text.Text.Length)
            ],
            Result = _build.Target.Constant(MeaningType.Reference, 0)
        };

        return Serving<IBoundaryForm>(Requirement.Boundary).WriteCross(
                   Family(Requirement.Boundary, ConvertsValues, slot),
                   Family(Requirement.Boundary, HostServices, slot),
                   hostCall,
                   CrossedWords.Of(hostCall),
                   _build.Target,
                   chosen.Parameters,
                   _build.Description.Set)
               ?? throw new EmissionException(
                   "Making a string the host contains returns the value naming it and this host call returned "
                   + "none.");
    }

    private long Constants()
    {
        var chosen = _build.Description.Of(Requirement.Store);

        return Serving<IStoreForm>(Requirement.Store).Bound(LifetimeClass.Constant, chosen.Parameters)
               - (_words?.Cells ?? 0);
    }

    private void DriveProgram(MeaningProgram program)
    {
        _tally.Offer();

        if (_forms?.For(program.Id) is not { Form: var form } chosen)
        {
            _tally.Declined(
                $"no Program form implements '{_build.Description.Of(Requirement.Program).Form}' and nothing writes a "
                + "program");

            return;
        }

        var recovers = form.Recovers(chosen.Parameters);
        foreach (var operation in program.Operations)
        {
            if (recovers.Contains(operation.Effect) || _executes.Contains(program.Id)) continue;

            _tally.Declined(
                $"{_reached.OfProgram(program.Id)}: it declares {operation.Effect} that the chosen Program form does "
                + "not recover");

            return;
        }

        if (!PlaceValues(program)) return;

        var declaredFrom = _build.Target.Routines.Count;
        var heldFrom = _build.Target.States.Count;
        ApiMethod? filler;
        _refusals = 0;
        _positionRoutines.Clear();
        _blockStarts.Clear();
        _blockStarts.UnionWith(program.Blocks());
        var plan = PathOf(program);
        try
        {
            _writing = program;
            _paths = plan;
            _stackPlan = _stackPlans.GetValueOrDefault(program.Id);
            _stackStep = null;
            filler = _executes.Contains(program.Id) && IsRecorded(program)
                ? null
                : form.Write(
                    _layout,
                    program,
                    _build.Variant,
                    _build.Target,
                    chosen.Parameters,
                    Related(),
                    this);
        }
        catch (Exception refused) when (refused is EmissionException or FormCompositionException
                                           or InvalidOperationException or NotSupportedException
                                           or ArgumentException)
        {
            _tally.Declined($"{_reached.OfProgram(program.Id)}: it is refused: {refused.Message}");
            RecordsRefused();
            WithdrawRoutines(declaredFrom);

            return;
        }
        finally
        {
            _writing = null;
            _paths = null;
            _stackPlan = null;
            _stackStep = null;
        }

        if (_refusals > 0)
        {
            _tally.Declined(
                $"{_reached.OfProgram(program.Id)}: it has {_refusals} operations or inputs with no position. The "
                + "whole program is refused and every routine of it is left raising");
            RecordsRefused();
            WithdrawRoutines(declaredFrom);

            return;
        }

        var held = _build.Target.States.Count - heldFrom;
        if (held > 0)
        {
            _tally.AddLocations(held);
            _tally.Declined(
                $"{_reached.OfProgram(program.Id)}: it is written into {held} locations the chosen Program form "
                + "declared for itself and its reader reads none of them");
            RecordsRefused();
            WithdrawRoutines(declaredFrom);

            return;
        }

        if (filler is not null)
        {
            _fillers.Add(filler);
            _tally.RecordRegions();
        }

        foreach (var (at, runs) in _positionRoutines) _routines.Add((program.Id, at, runs));
        if (plan is { Chosen: > 0 }) _plans[program.Id] = plan;
        if (_tablesPending.Count > 0) _tally.Executes();
        CommitRecords();

        _tally.Wrote();
        if (_stackCounts.TryGetValue(program.Id, out var counted))
            _tally.Pushes(counted.Pushed, counted.Copies, counted.Swaps, counted.Resting);

        if (plan is not null) _tally.Paths(plan.Chosen, plan.Plain);

        if (program.IsEntry) WriteEnter(program);
    }

    private BlockPaths? PathOf(MeaningProgram program)
    {
        if (_pathCell is null || _build.Target.Keys is not { } keys) return null;

        string? excluded = null;
        if (_executes.Contains(program.Id))
            excluded = "the program runs as records";
        else if (program.Regions.Any(region => region.Filter is not null)
                 || program.Operations.Any(operation => operation.Filtering))
            excluded = "the program holds a filter";

        return BlockPaths.Of(
            program,
            program.Blocks(),
            _pathCell,
            keys,
            Depths(program),
            _repeats.Contains(program.Id),
            _build.Variant.Seed,
            Pathing ^ unchecked((ulong)program.Id),
            excluded);
    }

    private void PutsPath(int pred, int dest, MeaningValue? taken)
    {
        if (_paths is null || !_paths.Writes(pred, dest)) return;

        // No branch is left for a folded condition. The constant decides the write here.
        if (taken is { Lifetime: LifetimeClass.Constant, Bits: 0 }) return;

        if (taken is null or { Lifetime: LifetimeClass.Constant })
        {
            _paths.Write(_build.Target, pred, dest);

            return;
        }

        var skip = _build.Target.Label();
        _build.Target.GoToWhen(taken, false, skip);
        _paths.Write(_build.Target, pred, dest);
        _build.Target.Mark(skip);
    }

    private void WithdrawRoutines(int declaredFrom)
    {
        var open = _build.Target.CurrentRoutine;
        if (open is not null) _build.Target.Withdraw(open);

        for (var at = declaredFrom; at < _build.Target.Routines.Count; at++)
            if (_build.Target.Routines[at] != open)
                _build.Target.Withdraw(_build.Target.Routines[at]);
    }

    private IFramesTemporaries? Framing()
    {
        return _catalog.Find(Requirement.Store, _build.Description.Of(Requirement.Store).Form) as IFramesTemporaries;
    }

    private void WriteRoom()
    {
        var widest = _frames.Count == 0 ? 0 : _frames.Max(frame => frame.Value + HeightOf(frame.Key));
        if (widest > 0 && Framing() is { } framing) framing.WriteRoom(_build.Target, widest, _build.Description.Of(Requirement.Store).Parameters);
    }

    private void SaveStack(bool taking)
    {
        _savedTop = taking && Framing() is { } framing ? framing.WriteTop(_build.Target) : null;
    }

    private void RestoreStack()
    {
        if (_savedTop is { } top && Framing() is { } framing) framing.WriteRestore(_build.Target, top);
    }

    private bool PlaceValues(MeaningProgram program)
    {
        try
        {
            var plan = Plan(program);
            _valuePlacements = MeaningPlacement.Place(program, _build.Description, _catalog, plan?.Values);
            _codes = _masks is null || _executes.Contains(program.Id)
                ? new Dictionary<MeaningValue, ValueCode>()
                : ValueCodes.Of(program, _collects, _seed);
            var activation = _build.Description.Of(Requirement.Activation);
            var held = Serving<IActivationForm>(Requirement.Activation).LiveValues(activation.Parameters);
            var holds = 0;
            foreach (var value in program.Stored())
                if (value.Lifetime is LifetimeClass.Activation)
                    holds++;

            if (holds <= held)
            {
                if (EngineInstruments.WritesPlacement) _tally.Places(program.Id, _valuePlacements);

                if (Framing() is { } framing) _frames[program.Id] = framing.FrameOf(_valuePlacements.Values, plan is not null);

                Planned(program, plan);

                return true;
            }

            _tally.Declined(
                $"{_reached.OfProgram(program.Id)}: it contains {holds} values for one activation and the chosen "
                + $"Activation form stores {held} of them in a record");
            _valuePlacements = new Dictionary<MeaningValue, ValuePlacement>();

            return false;
        }
        catch (Exception refused) when (refused is MeaningLiftRefusal or EmissionException
                                           or FormCompositionException or InvalidOperationException
                                           or ArgumentException or NotSupportedException)
        {
            _tally.Declined(
                $"{_reached.OfProgram(program.Id)}: its values could not be placed: {refused.Message}");
            _valuePlacements = new Dictionary<MeaningValue, ValuePlacement>();

            return false;
        }
    }

    private void WriteEnter(MeaningProgram program)
    {
        ApiMethod? opened = null;
        try
        {
            var boundary = _build.Description.Of(Requirement.Boundary);
            var activation = _build.Description.Of(Requirement.Activation);
            if (_catalog.Find(Requirement.Boundary, boundary.Form) is not IBoundaryForm hostCall
                || _catalog.Find(Requirement.Activation, activation.Form) is not IActivationForm entering)
                throw new EmissionException(
                    "This description chose a Boundary or Activation form no provider implements and the host enters "
                    + "nothing.");

            var records = Family(Requirement.Activation, ActivationRecords, null);
            var extent = entering.ExtentOf(program, activation.Parameters);

            List<MeaningType> takes = [];
            foreach (var _ in program.Parameters) takes.Add(WordMasks.Word);

            _tally.RecordRegions(_regionsStated, _receivers.Count);
            var entered = _build.Target.DeclareRoutine(
                EnteredThrough + program.Id, WordMasks.Word, takes);
            opened = entered;
            var received = _build.Target.Begin(entered);
            Trace(EngineTrace.Entering, program.Id);
            WriteRecovery();
            _words?.WriteStoresAtEntry(_build.Target);

            Trace(EngineTrace.Recovery, null);
            Memory();
            WriteOpening();
            Trace(EngineTrace.Opening, null);
            KeyBytes();

            Trace(EngineTrace.KeyBytes, null);
            DriveProgram();
            Trace(EngineTrace.Receivers, null);
            WriteStart(program);
            Trace(EngineTrace.Start, null);
            if (_openSide is not null) _build.Target.Call(_openSide, []);
            hostCall.WriteEntry(
                new ActivationAccess(records, Family(Requirement.Store, AddressableLocations, null)),
                program,
                NameOf(program.Id),
                extent,
                Transfer(program, received),
                _build.Target,
                boundary.Parameters);

            Trace(EngineTrace.Entry, null);

            // A stop inside the host's own entry starts fresh. An entry made from inside a carry-on restores the
            // interrupted activation once the walk returns.
            var outer = _carriedOn is null ? null : _build.Target.Read(_carriedOn);
            if (_carriedOn is not null)
                _build.Target.Write(_carriedOn, _build.Target.Constant(WordMasks.Word, 0));

            var walks = _walks
                        ?? throw new EmissionException(
                            "No routine was declared for the walk and the entry runs no program.");

            var starts = _build.Target.Constant(WordMasks.Word, NameOf(program.Id));
            if (_carriedBelow is { } below && outer is not null && _nested is { } count)
                _build.Target.Write(below, outer, _build.Target.Read(count));

            EnterWalk(walks, starts);

            if (_carriedOn is not null && outer is not null) _build.Target.Write(_carriedOn, outer);

            Trace(EngineTrace.WalkEnd, null);
            WriteLeave();
            Trace(EngineTrace.Leave, null);
            var returned = entering.WriteResult(
                records[ActivationRoutines.TakeResult],
                Family(Requirement.Store, AddressableLocations, null),
                _build.Target.Constant(WordMasks.Word, 0),
                _build.Target,
                activation.Parameters);

            Trace(EngineTrace.Return, returned);
            _build.Target.Return(returned);
            _build.Target.End();
            opened = null;
            _tally.Enters(program.Id, entered);
        }
        catch (Exception refused) when (refused is EmissionException or FormCompositionException
                                           or InvalidOperationException or ArgumentException
                                           or NotSupportedException)
        {
            if (opened is not null) _build.Target.Withdraw(opened);

            _tally.Declined(
                $"{_reached.OfProgram(program.Id)}: it is entered by nothing: {refused.Message}");
        }
    }

    private void WriteWalks()
    {
        var walking = _walks
                      ?? throw new EmissionException(
                          "No routine was declared for the walk and nothing runs a program.");

        var stepping = _steps
                       ?? throw new EmissionException(
                           "No routine was declared for a step of the walk and nothing runs a program.");

        var target = _build.Target;
        List<(MeaningProgram Program, ApiMethod Walks)> walks = [];
        foreach (var program in RunningPrograms())
            walks.Add((program, target.DeclareRoutine(ProgramWalked + program.Id, null, [])));

        foreach (var (program, inside) in walks) WriteWalks(program, inside);

        var named = target.Begin(stepping)[0];
        if (walks.Count == 0)
        {
            EngineRefusal.Raise(target, EngineRefusal.NoProgramRoutine);
            target.End();
            WriteNestedWalk(walking);
            ContinueWalk();
            MarkedWalk();
            EntryWalk();
            if (_filterWalks is { } absent) WriteNestedWalk(absent);

            return;
        }

        List<(long Number, EngineLabel Lands)> arms = [];
        foreach (var (program, _) in walks) arms.Add((NameOf(program.Id), target.Label()));

        var unnamed = target.Label();
        new DispatchTree(new WordStream(_build.Variant.Seed, Dispatching)).Write(target, named, arms, unnamed);
        for (var arm = 0; arm < walks.Count; arm++)
        {
            target.Mark(arms[arm].Lands);
            target.Call(walks[arm].Walks, []);
            target.Return(null);
        }

        target.Mark(unnamed);

        EngineRefusal.Raise(target, EngineRefusal.NoProgramRoutine);
        target.End();
        WriteNestedWalk(walking);
        ContinueWalk();
        MarkedWalk();
        EntryWalk();
        if (_filterWalks is { } filterWalking) WriteNestedWalk(filterWalking);
    }

    private void WriteNestedWalk(ApiMethod walking)
    {
        var target = _build.Target;
        var run = _nesting ?? throw new EmissionException("No run was declared for the programs a walk is inside.");
        var held = _nested ?? throw new EmissionException("No location was declared for how many programs a walk is inside.");
        var bounced = Bouncing();

        var named = target.Begin(walking)[0];
        WriteRoom();
        var one = target.Constant(WordMasks.Word, 1);
        var zero = target.Constant(WordMasks.Word, 0);
        var floor = target.Read(held);
        var over = target.Label();
        target.GoToWhen(
            target.Compare(
                MeaningRelation.Less, floor, target.Constant(WordMasks.Word, _nestedLive)),
            false,
            over);

        var outerFloor = _searchFloor is { } searched ? target.Read(searched) : null;
        if (_searchFloor is { } searching) target.Write(searching, floor);

        target.Write(run, named, floor);
        PushDepth(held, target.Compute(MeaningEffect.Add, WordMasks.Word, [floor, one]));
        target.Write(bounced.Returned, zero);

        if (Tails())
        {
            TailWalk(named, outerFloor, floor);
        }
        else if (_continueWalk is { } continues && _floorsBelow is { } floors && ReferenceEquals(walking, _walks))
        {
            // The loop is a separate routine. A clause that finds a handler in the host can continue the walk from the
            // activations the fault left live.
            if (outerFloor is not null) target.Write(floors, outerFloor, floor);

            target.Call(continues, [zero]);
            target.Return(null);
        }
        else
        {
            WalkLoop(floor, outerFloor, over, null);
        }

        target.Mark(over);
        EngineRefusal.Raise(target, EngineRefusal.NoActivationRoom);
        target.End();
    }

    private void ContinueWalk()
    {
        if (_continueWalk is not { } continues || _floorsBelow is not { } floors || _searchFloor is not { } searching)
            return;

        var target = _build.Target;
        var start = target.Begin(continues)[0];
        WriteRoom();
        var floor = target.Read(searching);
        var outer = target.Read(floors, floor);
        var over = target.Label();
        WalkLoop(floor, outer, over, start);
        target.Mark(over);
        EngineRefusal.Raise(target, EngineRefusal.NoActivationRoom);
        target.End();
    }

    private void WalkLoop(MeaningValue floor, MeaningValue? outerFloor, EngineLabel over, MeaningValue? endedAtFirst)
    {
        var target = _build.Target;
        var run = _nesting ?? throw new EmissionException("No run was declared for the programs a walk is inside.");
        var held = _nested ?? throw new EmissionException("No location was declared for how many programs a walk is inside.");
        var steps = _steps ?? throw new EmissionException("No routine was declared for a step of the walk.");
        var bounced = Bouncing();
        var one = target.Constant(WordMasks.Word, 1);
        var zero = target.Constant(WordMasks.Word, 0);

        var again = target.Label();
        var ended = target.Label();

        // A walk continued from a clause may start with the top program already ended. Writing its end before the loop
        // keeps the loop at one entry.
        if (endedAtFirst is not null)
        {
            target.GoToWhen(endedAtFirst, false, again);
            PopDepth(floor, outerFloor);
        }

        target.Mark(again);
        _words?.Lay(target);
        var top = target.Compute(MeaningEffect.Subtract, WordMasks.Word, [target.Read(held), one]);
        target.Call(steps, [target.Read(run, top)]);

        target.GoToWhen(
            target.Compare(MeaningRelation.Equal, target.Read(bounced.Bounced), zero), true, ended);

        target.Write(bounced.Bounced, zero);
        var deeper = target.Read(held);
        target.GoToWhen(
            target.Compare(
                MeaningRelation.Less, deeper, target.Constant(WordMasks.Word, _nestedLive)),
            false,
            over);

        if (_stopChain is { } stops && _bouncedChain is { } chained)
            target.Write(
                stops,
                target.Read(chained),
                target.Compute(MeaningEffect.Subtract, WordMasks.Word, [deeper, one]));

        if (_stopRecord is { } records && _bouncedRecord is { } recorded)
            target.Write(
                records,
                target.Read(recorded),
                target.Compute(MeaningEffect.Subtract, WordMasks.Word, [deeper, one]));

        if (Nests())
        {
            // The callee's walk is a host routine. It returns once the callee has ended with the program beneath it on
            // top.
            var walks = _walks ?? throw new EmissionException("No routine was declared for the walk.");
            target.Call(walks, [target.Read(bounced.BouncedTo)]);
            target.Write(bounced.Returned, one);
            RestoresPath();
            target.GoTo(again);
        }
        else
        {
            target.Write(run, target.Read(bounced.BouncedTo), deeper);
            PushDepth(held, target.Compute(MeaningEffect.Add, WordMasks.Word, [deeper, one]));
            target.GoTo(again);
        }

        target.Mark(ended);
        PopDepth(floor, outerFloor);
        target.GoTo(again);
    }

    private bool Nests()
    {
        return Protocol() is CallProtocol.Nested;
    }

    private bool Tails()
    {
        return Protocol() is CallProtocol.Tail;
    }

    private CallProtocol Protocol()
    {
        var protocol = Providers.Activation.CallProtocols.Of(_build.Description.Of(Requirement.Activation).Parameters);
        if (protocol is CallProtocol.Trampolined) return protocol;

        if (_stopChain is not null || _stopRecord is not null || _continueWalk is not null || _filterWalks is not null)
            throw new EmissionException("A build writing receivers cannot run an invocation as a nested or a tail call.");

        return protocol;
    }

    private void TailWalk(MeaningValue named, MeaningValue? outerFloor, MeaningValue floor)
    {
        var target = _build.Target;
        var steps = _steps ?? throw new EmissionException("No routine was declared for a step of the walk.");
        var kept = _walkFloor ?? throw new EmissionException("No location was declared for the depth a walk began at.");
        var prior = target.Read(kept);
        target.Write(kept, floor);
        _words?.Lay(target);
        target.Call(steps, [named]);
        target.Write(kept, prior);
        if (_searchFloor is { } restoring && outerFloor is not null) target.Write(restoring, outerFloor);

        target.Return(null);
    }

    private void PassOn()
    {
        var target = _build.Target;
        var run = _nesting ?? throw new EmissionException("No run was declared for the programs a walk is inside.");
        var held = _nested ?? throw new EmissionException("No location was declared for how many programs a walk is inside.");
        var steps = _steps ?? throw new EmissionException("No routine was declared for a step of the walk.");
        var kept = _walkFloor ?? throw new EmissionException("No location was declared for the depth a walk began at.");
        var bounced = Bouncing();
        var one = target.Constant(WordMasks.Word, 1);
        var zero = target.Constant(WordMasks.Word, 0);
        var ended = target.Label();

        _words?.Lay(target);
        target.GoToWhen(target.Compare(MeaningRelation.Equal, target.Read(bounced.Bounced), zero), true, ended);
        target.Write(bounced.Bounced, zero);
        var deeper = target.Read(held);
        var room = target.Label();
        target.GoToWhen(
            target.Compare(MeaningRelation.Less, deeper, target.Constant(WordMasks.Word, _nestedLive)), true, room);

        EngineRefusal.Raise(target, EngineRefusal.NoActivationRoom);
        target.Mark(room);
        var callee = target.Read(bounced.BouncedTo);
        target.Write(run, callee, deeper);
        PushDepth(held, target.Compute(MeaningEffect.Add, WordMasks.Word, [deeper, one]));
        target.Call(steps, [callee]);
        target.Return(null);

        target.Mark(ended);
        var lower = target.Compute(MeaningEffect.Subtract, WordMasks.Word, [target.Read(held), one]);
        target.Write(held, lower);
        var carries = target.Label();
        target.GoToWhen(target.Compare(MeaningRelation.Equal, lower, target.Read(kept)), false, carries);
        target.Return(null);

        target.Mark(carries);
        target.Write(bounced.Returned, one);
        RestoresPath();
        target.Call(steps, [target.Read(run, target.Compute(MeaningEffect.Subtract, WordMasks.Word, [lower, one]))]);
        target.Return(null);
    }

    private void PushDepth(ApiState held, MeaningValue count)
    {
        var target = _build.Target;
        var deepest = Deepest();
        var past = target.Label();
        target.GoToWhen(target.Compare(MeaningRelation.Less, target.Read(deepest), count), false, past);
        target.Write(deepest, count);
        target.Mark(past);
        target.Write(held, count);
    }

    private void PopDepth(MeaningValue floor, MeaningValue? outerFloor)
    {
        var target = _build.Target;
        var held = _nested ?? throw new EmissionException("No location was declared for how many programs a walk is inside.");
        var one = target.Constant(WordMasks.Word, 1);
        var lower = target.Compute(MeaningEffect.Subtract, WordMasks.Word, [target.Read(held), one]);
        target.Write(held, lower);
        var carries = target.Label();
        target.GoToWhen(target.Compare(MeaningRelation.Equal, lower, floor), false, carries);
        if (_searchFloor is { } restoring && outerFloor is not null) target.Write(restoring, outerFloor);

        target.Return(null);

        target.Mark(carries);
        target.Write(Bouncing().Returned, one);
        RestoresPath();
    }

    private void RestoresPath()
    {
        if (_pathCell is not { } cell || _pathReturn is not { } slots) return;

        var target = _build.Target;
        var held = _nested ?? throw new EmissionException("No location was declared for how many programs a walk is inside.");
        var caller = target.Compute(
            MeaningEffect.Subtract, WordMasks.Word, [target.Read(held), target.Constant(WordMasks.Word, 1)]);

        target.Write(cell, target.Read(slots, caller));
    }

    private int WalkNesting()
    {
        var set = _build.Description.Set;
        var nesting = Math.Min(set.ActivationBound, set.Needed.Nested);

        return nesting < ProgramFacts.UnboundedActivation
            ? nesting + NestedBeyond
            : (int)Providers.ExtentAndLifetime.Extents.NestedWhereUnbounded + NestedBeyond;
    }

    private void WriteWalks(MeaningProgram program, ApiMethod inside)
    {
        var target = _build.Target;
        var threaded = Family(Requirement.Control, StoresPosition, Threaded);
        var ended = Ends();
        var frame = _frames.GetValueOrDefault(program.Id);
        target.Begin(inside);
        if (frame > 0 && Framing() is { } framing) framing.WriteEnter(target, frame);

        Trace(EngineTrace.Walking, program.Id);

        var again = target.Label();
        var leaving = target.Label();

        if (_resumeHere is { } resume)
        {
            var begins = target.Label();
            target.GoToWhen(
                target.Compare(MeaningRelation.Equal, target.Read(resume), target.Constant(WordMasks.Word, 0)),
                true,
                begins);

            target.Write(resume, target.Constant(WordMasks.Word, 0));
            target.GoTo(again);
            target.Mark(begins);
        }

        if (_filterEntered is { } entered && program.Regions.Any(region => region.Filter is not null))
        {
            var begun = target.Label();
            target.GoToWhen(
                target.Compare(MeaningRelation.Equal, target.Read(entered), target.Constant(WordMasks.Word, 0)),
                true,
                begun);

            target.Write(entered, target.Constant(WordMasks.Word, 0));
            target.GoTo(again);
            target.Mark(begun);
        }

        if (program.Operations.Any(operation => operation.Effect is MeaningEffect.Invoke))
            target.GoToWhen(
                target.Compare(
                    MeaningRelation.Equal, target.Read(Bouncing().Returned), target.Constant(WordMasks.Word, 0)),
                false,
                again);

        target.Call(threaded[PositionRoutines.Land], [target.Constant(WordMasks.Word, StartOf(program))]);
        target.Mark(again);
        var at = target.Call(threaded[PositionRoutines.Current], [])
                 ?? throw new EmissionException(
                     "The position control is at is a value and the routine reading one returned none.");

        Trace(EngineTrace.Position, at);
        if (FindSoleRoutine(program) is { } every)
        {
            CallRoutine(every, at, ended, again, leaving);
            Bounces(leaving, frame);
            target.End();

            return;
        }

        List<(long Number, EngineLabel Lands)> arms = [];
        List<ApiMethod> routines = [];
        foreach (var (held, stands, runs) in _routines)
        {
            if (held != program.Id) continue;

            arms.Add((stands, target.Label()));
            routines.Add(runs);
        }

        var nowhere = target.Label();
        if (arms.Count > 0)
        {
            var pathed = _plans.TryGetValue(program.Id, out var plan)
                ? plan.Armed(
                    target,
                    arms.Where(arm => _blockNumbers.ContainsKey((program.Id, arm.Number)))
                        .Select(arm => (arm.Number, _blockNumbers[(program.Id, arm.Number)])))
                : null;

            new DispatchTree(new WordStream(_build.Variant.Seed, Walking ^ unchecked((ulong)program.Id)))
                .Write(target, at, arms, nowhere, pathed);

            for (var arm = 0; arm < arms.Count; arm++)
            {
                target.Mark(arms[arm].Lands);
                CallRoutine(routines[arm], at, ended, again, leaving);
            }
        }

        target.Mark(nowhere);
        Trace(EngineTrace.Nowhere, at);

        // An uncovered position is a destination computed from a seed other than the recovered one.
        EngineRefusal.Raise(target, EngineRefusal.NoProgramRoutine);
        Bounces(leaving, frame);
        target.End();
    }

    private void CallRoutine(ApiMethod runs, MeaningValue at, long ended, EngineLabel again, EngineLabel leaving)
    {
        var target = _build.Target;
        var carries = target.Call(runs, _takesPosition.Contains(runs) ? [at] : [])
                      ?? throw new EmissionException(
                          "A routine current a position returns where control stayed and this one "
                          + "returned nothing.");

        Trace(EngineTrace.RoutineResult, carries);
        target.GoToWhen(
            target.Compare(
                MeaningRelation.Equal, carries, target.Constant(WordMasks.Word, ended)),
            false,
            again);

        target.GoTo(leaving);
    }

    private void Bounces(EngineLabel leaving, long frame)
    {
        var target = _build.Target;
        target.Mark(leaving);
        if (frame > 0 && Framing() is { } framing) framing.WriteLeave(target, frame);

        if (Tails())
        {
            PassOn();

            return;
        }

        target.Return(null);
    }

    private (ApiState Bounced, ApiState BouncedTo, ApiState Returned) Bouncing()
    {
        return _bounced is { } bounced && _bouncedTo is { } bouncedTo && _returned is { } returned
            ? (bounced, bouncedTo, returned)
            : throw new EmissionException(
                "No location was declared for an invocation to pass its activation through.");
    }

    private ApiMethod? FindSoleRoutine(MeaningProgram program)
    {
        ApiMethod? alone = null;
        foreach (var (held, _, runs) in _routines)
        {
            if (held != program.Id) continue;
            if (!_takesPosition.Contains(runs)) return null;
            if (alone is not null && alone != runs) return null;

            alone = runs;
        }

        return alone;
    }

    private void Trace(long site, MeaningValue? word)
    {
        EngineTrace.At(_build.Target, _traces, site, word);
    }

    private void Trace(long site, long word)
    {
        if (_traces is null) return;

        EngineTrace.At(_build.Target, _traces, site, NextNumber(word));
    }

    private void WriteLeave()
    {
        if (!_build.Description.Set.Needs(Requirement.Faults)) return;

        var chosen = _build.Description.Of(Requirement.Faults);
        Serving<IFaultsForm>(Requirement.Faults).WriteLeave(
            Family(Requirement.Faults, FaultReachable, null), _build.Target, chosen.Parameters);
    }

    private void WriteStart(MeaningProgram entry)
    {
        var chosen = _build.Description.Of(Requirement.Control);
        var form = Serving<IControlForm>(Requirement.Control);
        for (var slot = 0; slot < _build.Run.Count; slot++)
            form.WriteStart(
                Family(Requirement.Control, Redirectable, slot)[RedirectionRoutines.Start],
                StartOf(entry),
                KeysOf(slot),
                _build.Target,
                chosen.Parameters);
    }

    private ControlKeys KeysOf(int slot)
    {
        _recovered ??= SeedWords.Recovered(_build.Description, _seed);

        return ControlKeys.ForSlot(_build.Variant, _build.Run.Absolute(slot), _recovered, _words);
    }

    private IReadOnlyList<MeaningProgram> RunningPrograms()
    {
        List<MeaningProgram> current = [];
        HashSet<int> stated = [];
        foreach (var (program, _, _) in _routines)
            if (stated.Add(program))
                current.Add(_programs[program]);

        return current;
    }

    private long StartOf(MeaningProgram program)
    {
        var start = Forms.For(program.Id);

        return start.Form.PositionOf(_layout, program, 0, _build.Variant, start.Parameters);
    }

    private void WriteRecovery()
    {
        if (!_build.Description.Set.Needs(Requirement.Seed)) return;

        // Check the names before recovering the root. Every name is chosen from the watermark and a repack that renames
        // one has already moved the heap that the build folded.
        if (NameFold.FindHostCall(_build.Target) is { } names) _build.Target.Call(names, []);

        // Nothing compares the recovered root. A changed watermark byte gives another root and every derived key is
        // wrong.
        _build.Target.Call(_build.Api(Requirement.Seed).EntryFor(ReachesSeed), []);
        _tally.Recovers();

        if (_build.Description.Set.Needs(Requirement.Masking))
            _build.Target.Call(_build.Api(Requirement.Masking).EntryFor(MaskingSites.OpensDerived), []);

        if (_uneven is { } uneven && RunKeyed() is { } slot)
            _build.Target.Write(
                uneven,
                _build.Target.Read(
                    _build.Api(Requirement.Masking).StateFor(MaskingSites.DerivedRunCapability), NextNumber(slot)));

        if (_build.Description.Set.Needs(Requirement.Control) && _build.Target.Keys is null)
            _build.Target.Call(Family(Requirement.Control, OpensDerivedKeys, Threaded)[0], []);
    }

    private void Memory()
    {
        if (!_build.Description.Set.Needs(Requirement.Store)) return;

        if (_memoryRoutine is not null)
        {
            _build.Target.Once(
                _memoryFlag
                ?? throw new EmissionException("No guard was declared for the memory and it is written every entry."),
                _memoryRoutine);

            return;
        }

        WriteMemoryRoutine();
    }

    private void WriteMemoryRoutine()
    {
        MemoryClear.Write(
            _build.Target,
            _memoryProgress
            ?? throw new EmissionException(
                "No location was declared for how far the program's own memory is written and the entry writes none of "
                + "it."),
            Family(Requirement.Store, AddressableLocations, null)[StoreRoutines.Write],
            MemoryClear.RunsToClear(
                _build.Description,
                Serving<IStoreForm>(Requirement.Store).Bound(
                    LifetimeClass.Dynamic, _build.Description.Of(Requirement.Store).Parameters),
                _collects ? _heap : null));
    }

    private void KeyBytes()
    {
        var material = _material
                       ?? throw new EmissionException(
                           "No routine was declared for the material and the entry writes none of it.");

        if (!_build.Target.Isolates)
        {
            _build.Target.Call(material, []);

            return;
        }

        _build.Target.Once(
            _materialFlag
            ?? throw new EmissionException("No guard was declared for the material and it is written every entry."),
            material);
    }

    private void WriteOpening()
    {
        if (EngineOpening.Of(_catalog, _build.Description) is not { Count: > 0 } opened) return;

        var puts = Family(Requirement.Store, AddressableLocations, null)[StoreRoutines.Write];
        EngineOpening.Write(
            _build.Target, Related(), opened, word => WriteStore(puts, word.Where, word.At, NextNumber(word.Value)));
    }

    private void DriveProgram()
    {
        if (_receivers.Count == 0) return;

        var chosen = _build.Description.Of(Requirement.Faults);
        Serving<IFaultsForm>(Requirement.Faults).WriteAll(
            Family(Requirement.Faults, FaultReachable, null), _receivers, _build.Target, chosen.Parameters);
        WriteSearchTable();
    }

    private void CollectReceivers()
    {
        _regionReceivers.Clear();
        _handlerReceivers.Clear();
        _regionsStated = 0;
        List<CatchReceiver> named = [];
        foreach (var position in _programs.Keys.Order())
        {
            var program = _programs[position];
            var apart = ProgramFacts.ReceivedApart(program);
            if (program.Regions.Count == 0 && apart.Count == 0) continue;

            _regionsStated += program.Regions.Count;
            _writing = program;
            var laid = new CatchReceiver?[program.Regions.Count];
            List<(int Handler, long At)> current = [];
            try
            {
                for (var region = 0; region < laid.Length; region++)
                    NameOfCallee(program, named.Count, laid, region);

                foreach (var handler in apart) current.Add((handler, PositionOf(handler)));
            }
            catch (Exception refused) when (refused is EmissionException or FormCompositionException
                                               or InvalidOperationException or ArgumentException
                                               or NotSupportedException)
            {
                _tally.Declined(
                    $"{_reached.OfProgram(position)}: its regions could not be written: {refused.Message}");

                continue;
            }
            finally
            {
                _writing = null;
            }

            for (var region = 0; region < laid.Length; region++)
            {
                var receiver = laid[region]
                               ?? throw new EmissionException(
                                   "Every region of a program is named before the names are read but one was not.");

                _regionReceivers[(position, region)] = receiver;
                named.Add(receiver);
            }

            foreach (var (handler, at) in current)
            {
                var receiver = new CatchReceiver(program.Operations[handler], named.Count, at, null);
                _handlerReceivers[(position, handler)] = receiver;
                named.Add(receiver);
            }
        }

        _receivers = named;
    }

    private CatchReceiver NameOfCallee(MeaningProgram program, int before, CatchReceiver?[] laid, int region)
    {
        if (laid[region] is { } already) return already;

        var stated = program.Regions[region];
        var enclosing = stated.Enclosing is { } outward
            ? NameOfCallee(program, before, laid, outward)
            : null;

        var made = new CatchReceiver(
            program.Operations[stated.Receiver],
            before + region,
            PositionOf(stated.Receiver),
            enclosing,
            stated.Pending is { } owes ? PositionOf(owes) : null,
            stated.Filter is { } filter ? PositionOf(filter) : null,
            NameOf(program.Id));
        laid[region] = made;

        return made;
    }

    private IReadOnlyList<MeaningValue> Transfer(
        MeaningProgram program, IReadOnlyList<MeaningValue> received)
    {
        IReadOnlyList<ApiMethod>? family = null;
        List<MeaningValue> carried = [];
        for (var at = 0; at < received.Count; at++)
        {
            if (at >= program.Arguments || at >= program.HostArguments.Count || !program.HostArguments[at])
            {
                carried.Add(received[at]);

                continue;
            }

            // The first slot's folding serves all slots. They differ only in how the arithmetic is written.
            family ??= Family(Requirement.Boundary, Boundaries.ConvertsValues, 0);
            carried.Add(Boundaries.Unfolded(family, _build.Target, received[at]));
        }

        return carried;
    }

    private IReadOnlyList<ApiMethod> Family(Requirement requirement, string capability, int? slot)
    {
        var chosen = _build.Description.Of(requirement);

        return _build.Api(requirement, chosen.EmitsPerSlot ? slot : null).EntriesFor(capability);
    }

    private long PositionOf(int operation)
    {
        var writing = _writing
                      ?? throw new EmissionException(
                          "No program is being written and no position of one is counted.");
        var counting = Forms.For(writing.Id);

        return counting.Form.PositionOf(_layout, writing, operation, _build.Variant, counting.Parameters);
    }

    private long NameOf(int program)
    {
        var naming = Forms.For(program);

        return naming.Form.NameOf(_layout, program, naming.Parameters);
    }

    private ProgramFormChoice FormOfWriting()
    {
        var writing = _writing
                      ?? throw new EmissionException(
                          "No program is being written and no form writes its recoveries.");

        return Forms.For(writing.Id);
    }

    private TForm Serving<TForm>(Requirement requirement)
        where TForm : class, IFormProvider
    {
        var chosen = _build.Description.Of(requirement);

        return _catalog.Find(requirement, chosen.Form) as TForm
               ?? throw new EmissionException(
                   $"The {requirement} form '{chosen.Form}' is implemented by no provider that writes one and an "
                   + "operation of that requirement is written by nothing.");
    }
}
