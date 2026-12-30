using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;


namespace CyutieVM.Core.Generate.Emit;

/// <summary>Emits a reader as meaning programs for a check to run.</summary>
internal sealed class MeaningTarget : IEngineTarget
{
    private readonly Dictionary<ApiState, MeaningValue> _values = new();
    private readonly List<ApiState> _holds = [];
    private readonly Dictionary<ApiMethod, int> _at = new();
    private readonly Dictionary<ApiShape, ApiMethod> _makes = new();
    private readonly Dictionary<ApiMethod, MeaningProgram> _written = new();
    private readonly List<ApiMethod> _order = [];
    private readonly List<ApiMethod> _hostCalls = [];
    private readonly HashSet<string> _expected = new(StringComparer.Ordinal);
    private readonly int _from;
    private readonly KeyWords? _standing;
    private readonly HashSet<string> _declared = new(StringComparer.Ordinal);
    private readonly HashSet<ApiState> _exchanged = [];

    private readonly List<Step> _steps = [];
    private readonly Dictionary<EngineLabel, int> _labelPositions = new();
    private readonly List<EngineLabel> _pending = [];
    private readonly HashSet<MeaningValue> _allocated = [];
    private readonly HashSet<MeaningValue> _released = [];

    private EmittedBody? _body;
    private MeaningValue? _result;
    private int? _qualifying;
    private int _minted;
    private int _protectedFrom = -1;
    private EngineLabel? _past;

    public MeaningTarget(int from = 0, KeyWords? current = null)
    {
        if (from < 0)
            throw new EmissionException("A target numbers its programs from a position that is not negative.");

        _from = from;
        _standing = current;
    }

    public IReadOnlyList<ApiState> States => _holds;

    public IReadOnlyList<ApiMethod> Routines => _order;

    public ApiMethod? CurrentRoutine => _body?.Routine;

    public IReadOnlyList<ApiMethod> HostCalls => _hostCalls;

    private IReadOnlyList<MeaningValue> Received { get; set; } = [];

    private EmittedBody Open =>
        _body ?? throw new EmissionException("No body is open and there is nothing to write this into.");

    public MeaningValue Provides(ApiState state)
    {
        return _values.TryGetValue(state, out var value)
            ? value
            : throw new EmissionException($"{state} was not declared by this target.");
    }

    public MeaningProgram? Wrote(ApiMethod routine)
    {
        return _written.GetValueOrDefault(routine);
    }

    public void Qualifying(int? slot)
    {
        if (slot is { } stated && stated < 0)
            throw new EmissionException($"A slot number cannot be negative and {stated} is.");

        _qualifying = slot;
    }

    public ApiState DeclareState(string name, MeaningType type)
    {
        return Hold(new ApiState(RefusedTwice(name), type, null));
    }

    public ApiState DeclareExtent(string name, MeaningType type, int locations)
    {
        return Hold(new ApiState(RefusedTwice(name), type, locations));
    }

    /// <summary>Declares shared values that change only by exchange.</summary>
    public ApiState DeclareExchanged(string name, int locations)
    {
        var held = DeclareExtent(name, WordMasks.Word, locations);
        _exchanged.Add(held);

        return held;
    }

    public ApiState DeclareClaimedRun(string name, MeaningType type, int locations)
    {
        return DeclareExtent(name, type, locations);
    }

    public ApiState DeclareSetOnce(string name, MeaningType type)
    {
        return DeclareState(name, type);
    }

    public ApiMethod DeclareRoutine(string name, MeaningType? result, IReadOnlyList<MeaningType> parameters)
    {
        var entry = new ApiMethod(RefusedTwice(name), false, result, parameters);

        _at[entry] = _from + _order.Count;
        _order.Add(entry);

        return entry;
    }

    /// <summary>Declares the interface's members as programs and the host call that creates an instance.</summary>
    public ApiShape DeclareInterface(FrameworkInterface face, string name, IReadOnlyList<MeaningType> held)
    {
        RefusedTwice(name);

        List<ApiMethod> members = [];
        foreach (var (member, result, parameters) in ApiShape.Shapes(face))
            members.Add(DeclareRoutine($"{name}.{member}", result, [.. held, .. parameters]));

        Expects(Qualified(name));
        var declared = new ApiShape(face, name, held, members);
        _makes[declared] = DeclareHostCall(name, MeaningType.Reference, held);

        return declared;
    }

    public MeaningValue Instance(ApiShape face, IReadOnlyList<MeaningValue> held)
    {
        face.AssertContains(held);

        return _makes.TryGetValue(face, out var makes)
            ? Call(makes, held)
              ?? throw new EmissionException($"{face} is made by a host call that returns nothing.")
            : throw new EmissionException($"{face} was not declared by this target.");
    }

    public ApiMethod DeclareHostCall(string name, MeaningType? result, IReadOnlyList<MeaningType> parameters)
    {
        var entry = new ApiMethod(Qualified(name), true, result, parameters);

        if (!_expected.Contains(entry.Name))
            throw new EmissionException(
                $"The host call '{entry.Name}' is one no level is given to provide and nothing beneath this engine "
                + "returns it.");

        foreach (var taken in _hostCalls)
            if (string.Equals(taken.Name, entry.Name, StringComparison.Ordinal))
                throw new EmissionException($"The host call '{entry.Name}' is already declared by this target.");

        _hostCalls.Add(entry);

        return entry;
    }

    /// <summary>Declares that the level beneath provides the host call of one name.</summary>
    public void Expects(string name)
    {
        if (name.Length == 0)
            throw new EmissionException("A host call a level provides declares a name.");

        if (!_expected.Add(name))
            throw new EmissionException($"The host call '{name}' is already one a level provides.");
    }

    public IReadOnlyList<MeaningValue> Begin(ApiMethod routine)
    {
        if (_body is not null)
            throw new EmissionException($"{_body.Routine} is open and {routine} cannot be.");

        if (!_at.ContainsKey(routine))
            throw new EmissionException($"{routine} was not declared as a routine of this target.");

        if (_written.ContainsKey(routine))
            throw new EmissionException($"{routine} already contains a body.");

        _body = new EmittedBody(routine);
        _steps.Clear();
        _labelPositions.Clear();
        _pending.Clear();
        _allocated.Clear();
        _released.Clear();
        _result = null;
        _protectedFrom = -1;
        _past = null;

        List<MeaningValue> received = [];
        foreach (var parameter in routine.Parameters)
            received.Add(new MeaningValue(_minted++, LifetimeClass.Activation, parameter));

        Received = received;

        return received;
    }

    public void End()
    {
        var routine = Open.Routine;
        Open.Close();

        List<MeaningOp> operations = [];
        foreach (var step in _steps)
            operations.Add(step.Operation(_labelPositions));

        var program = new MeaningProgram
        {
            Id = _at[routine],
            Reaches = Reachable(),
            Operations = ReturningCalls.After(operations, () => _minted++),
            Parameters = Received,
            Result = _result
        };

        program.AssertFormFree();
        _written[routine] = program;

        _body = null;
    }

    public void Withdraw(ApiMethod routine)
    {
        if (!_at.TryGetValue(routine, out var id))
            throw new EmissionException($"{routine} was not declared as a routine of this target.");

        if (_body is { } open)
        {
            if (open.Routine != routine)
                throw new EmissionException($"{open.Routine} is open and {routine} cannot be withdrawn here.");

            _body = null;
        }

        List<MeaningValue> takes = [];
        foreach (var parameter in routine.Parameters)
            takes.Add(new MeaningValue(_minted++, LifetimeClass.Activation, parameter));

        var raising = new MeaningProgram
        {
            Id = id,
            Reaches = Reachable(),
            Operations =
            [
                new MeaningOp
                {
                    Effect = MeaningEffect.Raise,
                    Operands = [new MeaningValue(_minted++, MeaningType.Reference, 0)],
                    CanFault = true
                }
            ],
            Parameters = takes
        };

        raising.AssertFormFree();
        _written[routine] = raising;
    }

    public MeaningValue Relating(Func<MeaningValue> write)
    {
        return write();
    }

    public MeaningValue Constant(MeaningType type, long bits)
    {
        return new MeaningValue(_minted++, type, bits);
    }

    public MeaningValue FrameWord()
    {
        return Constant(WordMasks.Word, 0);
    }

    public MeaningValue Compute(MeaningEffect effect, MeaningType type, IReadOnlyList<MeaningValue> operands)
    {
        ComputedEffects.Assert(effect, type, operands);

        var faults = ComputedEffects.Faults(effect);
        Open.State(faults);

        var result = Value(type);
        Record(new Step(effect, [.. operands], result, faults));

        return result;
    }

    public MeaningValue Compare(MeaningRelation relation, MeaningValue left, MeaningValue right)
    {
        ComputedEffects.AssertComparable(relation, left, right);
        Open.State();

        var result = Value(MeaningType.Flag);
        Record(new Step(MeaningEffect.Compare, [left, right], result, false) { Relation = relation });

        return result;
    }

    public MeaningValue Read(ApiState state, MeaningValue? at = null)
    {
        var location = Provides(state);
        state.AssertAddressed(at);

        Open.State();

        var result = Value(state.Type);
        Record(new Step(
            MeaningEffect.Read, at is null ? [location] : [location, at], result, false));

        return result;
    }

    public void Write(ApiState state, MeaningValue value, MeaningValue? at = null)
    {
        if (_exchanged.Contains(state))
            throw new EmissionException($"{state} is changed by an exchange alone but this writes it.");

        Put(state, value, at);
    }

    public void WriteRun(ApiState extent, long from, IReadOnlyList<long> words)
    {
        for (var at = 0; at < words.Count; at++)
            Write(extent, Constant(extent.Type, words[at]), Constant(WordMasks.Word, from + at));
    }

    public MeaningValue Exchange(ApiState state, MeaningValue at, MeaningValue expected, MeaningValue replacement)
    {
        if (!_exchanged.Contains(state))
            throw new EmissionException($"{state} was not declared exchanged and nothing exchanges it.");

        state.AssertStorable(expected);
        state.AssertStorable(replacement);
        var held = Read(state, at);
        var past = Label();
        GoToWhen(Compare(MeaningRelation.NotEqual, held, expected), true, past);
        Put(state, replacement, at);
        Mark(past);

        return held;
    }

    public MeaningValue Allocate(MeaningValue where)
    {
        ComputedEffects.AssertAddresses(MeaningEffect.Allocate, where);
        Open.State();

        var allocated = new MeaningValue(_minted++, LifetimeClass.Dynamic, where.Type);
        Record(new Step(MeaningEffect.Allocate, [where], allocated, false));
        _allocated.Add(allocated);

        return allocated;
    }

    public void Release(MeaningValue allocated)
    {
        if (!_allocated.Remove(allocated))
            throw new EmissionException(
                $"This body cannot free value {allocated.Id} because it did not allocate it.");

        Open.State();
        Record(new Step(MeaningEffect.Release, [allocated], null, false));
        _released.Add(allocated);
    }

    public MeaningValue? Call(ApiMethod entry, IReadOnlyList<MeaningValue> arguments)
    {
        entry.AssertAccepts(arguments);
        Open.State(canFault: true);

        var result = entry.Result is { } resultType ? Value(resultType) : null;
        if (entry.CallsHost)
        {
            if (!_hostCalls.Contains(entry))
                throw new EmissionException($"{entry} was not declared by this target.");

            Record(new Step(MeaningEffect.Cross, [.. arguments], result, true) { HostCall = entry.Name });

            return result;
        }

        if (!_at.TryGetValue(entry, out var callee))
            throw new EmissionException($"{entry} was not declared by this target.");

        Record(new Step(MeaningEffect.Invoke, [.. arguments], result, true) { Callee = callee });

        return result;
    }

    public bool Isolates => false;

    public bool IsRunKeyed => false;

    public bool RunByClr => true;

    public bool RelatesAtSites => true;

    public KeyWords? Keys => _standing;

    public bool HasClauses => false;

    public void Once(ApiState guard, ApiMethod initializes)
    {
        var laid = Label();
        GoToWhen(Read(guard), true, laid);
        Write(guard, Constant(guard.Type, 1));
        Call(initializes, []);
        Mark(laid);
    }

    public void Serving(Requirement? requirement)
    {
    }

    public void Return(MeaningValue? value)
    {
        Open.AssertOutsideReceiver("answers");
        Open.Routine.AssertReturns(value);
        Open.State();

        _result ??= value;
        Record(new Step(MeaningEffect.Return, value is null ? [] : [value], null, false));
        Open.Left();
    }

    public void Raise(MeaningValue fault)
    {
        if (!fault.Type.IsReference)
            throw new EmissionException("A fault is a reference but this one is not.");

        Open.AssertOutsideReceiver("raises");
        Open.State(canFault: true);

        Record(new Step(MeaningEffect.Raise, [fault], null, true));
        Open.Left();
    }

    public EngineLabel Label()
    {
        return Open.Label();
    }

    public void Mark(EngineLabel destination)
    {
        Open.Place(destination);
        _pending.Add(destination);
    }

    public void GoTo(EngineLabel destination)
    {
        Open.AssertOwn(destination);
        Open.AssertOpen();

        _steps[^1].Goes.Add((destination, null, true));
        Open.Left();
    }

    public void GoToWhen(MeaningValue condition, bool whenSet, EngineLabel destination)
    {
        ComputedEffects.AssertIsInteger(MeaningEffect.Select, condition);
        Open.AssertOwn(destination);
        Open.AssertOpen();

        _steps[^1].Goes.Add((destination, condition, whenSet));
    }

    public void Protect()
    {
        Open.Protect();
        _protectedFrom = _steps.Count;
        _past = Label();
    }

    public MeaningValue Accept()
    {
        if (!Open.Protecting)
            throw new EmissionException("No protected run is open and no receiver can take a fault from one.");

        // Control that reaches the end of the run continues past the receiver.
        if (Open.Reachable)
        {
            Open.AssertOpen();
            _steps[^1].Goes.Add((_past!, null, true));
        }

        Open.Accept();
        Open.State();

        var fault = Value(MeaningType.Reference);
        var receiver = _steps.Count;
        Record(new Step(MeaningEffect.Accept, [], fault, false));

        for (var at = _protectedFrom; at < receiver; at++)
            if (_steps[at].CanFault)
                _steps[at].Handler = receiver;

        return fault;
    }

    public void Accepted()
    {
        if (!Open.Receiving)
            throw new EmissionException("No receiver is open to close.");

        Open.Accepted();
        Mark(_past!);

        _protectedFrom = -1;
        _past = null;
    }

    public MeaningValue OpenFilter()
    {
        throw new NotSupportedException("A meaning program declares no filter of a protected run.");
    }

    public MeaningValue CloseFilter(MeaningValue verdict)
    {
        throw new NotSupportedException("A meaning program declares no filter of a protected run.");
    }

    public void TryClause()
    {
        throw new NotSupportedException("A meaning program declares no clause that runs once a handler is found.");
    }

    public void OpenClause()
    {
        throw new NotSupportedException("A meaning program declares no clause that runs once a handler is found.");
    }

    public void CloseClause()
    {
        throw new NotSupportedException("A meaning program declares no clause that runs once a handler is found.");
    }

    private IReadOnlyList<MeaningValue> Reachable()
    {
        return [.. _values.Values];
    }

    private void Put(ApiState state, MeaningValue value, MeaningValue? at)
    {
        var location = Provides(state);
        state.AssertAddressed(at);
        state.AssertStorable(value);

        Open.State();

        Record(new Step(
            MeaningEffect.Write, at is null ? [value] : [value, at], location, false));
    }

    private ApiState Hold(ApiState state)
    {
        _values[state] = new MeaningValue(_minted++, LifetimeClass.Dynamic, state.Type);

        _holds.Add(state);

        return state;
    }

    private string RefusedTwice(string name)
    {
        var declared = Qualified(name);
        if (!_declared.Add(declared))
            throw new EmissionException($"This target already declares '{declared}'.");

        return declared;
    }

    private string Qualified(string name)
    {
        return _qualifying is { } slot ? SlotRun.Qualified(name, slot) : name;
    }

    private MeaningValue Value(MeaningType type)
    {
        return new MeaningValue(_minted++, LifetimeClass.Activation, type);
    }

    private void Record(Step step)
    {
        foreach (var operand in step.Operands)
            if (_released.Contains(operand))
                throw new EmissionException($"Value {operand.Id} was given up and nothing reaches it here.");

        foreach (var destination in _pending)
            _labelPositions[destination] = _steps.Count;

        _pending.Clear();
        _steps.Add(step);
    }

    private sealed class Step
    {
        public Step(MeaningEffect effect, IReadOnlyList<MeaningValue> operands, MeaningValue? result, bool canFault)
        {
            Effect = effect;
            Operands = operands;
            Result = result;
            CanFault = canFault;
        }

        public MeaningEffect Effect { get; }

        public IReadOnlyList<MeaningValue> Operands { get; }

        public MeaningValue? Result { get; }

        public bool CanFault { get; }

        public int? Callee { get; init; }

        public MeaningRelation? Relation { get; init; }

        public bool ReadsSigned => Operands.Count > 0 && Operands[0].Type is { IsSigned: true, IsFloating: false };

        public string? HostCall { get; init; }

        public int? Handler { get; set; }

        public List<(EngineLabel Destination, MeaningValue? Condition, bool WhenSet)> Goes { get; } = [];

        public MeaningOp Operation(IReadOnlyDictionary<EngineLabel, int> stands)
        {
            List<(int Target, MeaningValue? Condition, bool WhenSet)> successors = [];
            foreach (var (destination, condition, whenSet) in Goes)
                successors.Add((
                    stands.TryGetValue(destination, out var target)
                        ? target
                        : throw new EmissionException($"{destination} is never placed in this body."),
                    condition,
                    whenSet));

            return new MeaningOp
            {
                Effect = Effect,
                Operands = Operands,
                Result = Result,
                Callee = Callee,
                Relation = Relation,
                ConvertsTo = Effect is MeaningEffect.Convert ? Result?.Type : null,
                ReadsSigned = ReadsSigned,
                HostCall = HostCall,
                CanFault = CanFault,
                Handler = Handler,
                Control = successors.Count == 0 ? MeaningControl.None : new MeaningControl(successors)
            };
        }
    }
}
