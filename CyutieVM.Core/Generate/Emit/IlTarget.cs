using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Emit.Masked;
using CyutieVM.Core.Generate.Emit.Memory;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Emits a reader as host IL into one type of one module.</summary>
internal sealed partial class IlTarget : IEngineTarget
{
    private const int MostMethods = 1 << 15;

    private const ulong Domain = 0x44_45_43_4C_41_52_45_44UL;

    private const long WriteKind = 1;

    private const long Done = 2;

    private const int Spins = 32;

    private readonly Dictionary<string, IMethodDescriptor> _supplied = new(StringComparer.Ordinal);
    private readonly Dictionary<ApiState, FieldDefinition> _fields = new();
    private readonly Dictionary<ApiMethod, MethodDefinition> _routines = new();
    private readonly Dictionary<ApiMethod, IMethodDescriptor> _hostCalls = new();
    private readonly List<ApiState> _holds = [];
    private readonly List<ApiMethod> _crossed = [];
    private readonly List<ApiMethod> _order = [];
    private readonly HashSet<string> _declared = new(StringComparer.Ordinal);
    private readonly Dictionary<MethodDefinition, string> _methodNames = new();
    private readonly Dictionary<ApiState, Requirement?> _declaredFor = new();
    private readonly List<StateSite> _sites = [];
    private readonly RoutineCalls _calls = new();
    private readonly HashSet<ApiState> _laidOnce = [];
    private readonly HashSet<ApiState> _exchanged = [];
    private readonly HashSet<ApiState> _claimedRuns = [];
    private readonly Dictionary<ApiState, ApiState> _reaches = new();
    private Lazy<KeyWords?>? _opensKeyWords;

    private readonly Dictionary<MeaningValue, CilLocalVariable> _locals = new();
    private readonly Dictionary<MeaningValue, long> _constants = new();
    private readonly HashSet<MeaningValue> _stated = new();
    private readonly HashSet<CilInstruction> _statedLoads = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<MeaningValue> _numbers = new();
    private readonly HashSet<CilInstruction> _numberLoads = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<MeaningValue, Parameter> _arguments = new();
    private readonly Dictionary<EngineLabel, CilInstruction> _labelInstructions = new();
    private readonly Dictionary<MeaningValue, MaskedWord> _splits = new();
    private readonly HashSet<MeaningValue> _allocated = [];
    private readonly HashSet<MeaningValue> _released = [];
    private readonly HashSet<CilInstruction> _related = new(ReferenceEqualityComparer.Instance);

    private readonly ModuleDefinition _module;
    private readonly WordStream _naming;
    private readonly NameGenerator _nameGenerator;
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);
    private readonly List<TypeDefinition> _owned = [];

    private EmittedBody? _body;
    private HostHandles? _handles;
    private CilMethodBody? _method;
    private int? _qualifying;
    private int _minted;
    private int _protectedFrom = -1;
    private int _receivedFrom = -1;
    private int _filteredFrom = -1;
    private int _cleanupFrom = -1;
    private int _clauseFrom = -1;
    private EngineLabel? _past;
    private EngineLabel? _cleanupPast;
    private Requirement? _serving;

    public IlTarget(
        ModuleDefinition module, TypeDefinition holder, ulong naming, NameGenerator generator,
        IsolationShape? isolation = null)
    {
        _module = module;
        Holder = holder;
        _naming = new WordStream(naming, Domain);
        _nameGenerator = generator;

        if (holder.DeclaringModule != module)
            throw new ArgumentException("This holder belongs to another module.", nameof(holder));

        _isolation = isolation;
        if (isolation is not null) _opened = CreateOpenSide();
    }

    /// <summary>Gets the type that every location and routine this target declares is placed in.</summary>
    public TypeDefinition Holder { get; }

    public IReadOnlyList<ApiState> States => _holds;

    public bool RunByClr { get; init; } = true;

    public bool RelatesAtSites { get; init; } = true;

    /// <summary>Gets whether a run of this engine chooses a value of its own. It does once the callee exists.</summary>
    public bool IsRunKeyed => _supplied.ContainsKey(RunWord.Named);

    /// <summary>Gets every instruction a store site's relation was written as.</summary>
    public IReadOnlySet<CilInstruction> Related => _related;

    /// <summary>Gets every instruction that loads a number one of the program's own operands states.</summary>
    public IReadOnlySet<CilInstruction> StatedLoads => _statedLoads;

    /// <summary>Gets every instruction that loads a number the program only computes with.</summary>
    public IReadOnlySet<CilInstruction> NumberLoads => _numberLoads;

    public IReadOnlyList<ApiMethod> Routines => _order;

    public ApiMethod? CurrentRoutine => _body?.Routine;

    public IReadOnlyList<ApiMethod> HostCalls => _crossed;

    public RoutineCalls Reaches => _calls;

    /// <summary>
    ///     Gets the declared types. The holder comes first and is followed by the owner's types and every face.
    /// </summary>
    public IReadOnlyList<TypeDefinition> Declared =>
        [Holder, .. _owned, .. _faces.Values.Select(face => face.Type)];

    public MethodDefinition? OpenRoutine => _body is { } open ? Realises(open.Routine) : null;

    private EmittedBody Open =>
        _body ?? throw new EmissionException("No body is open and there is nothing to write this into.");

    private CilMethodBody Body =>
        _method ?? throw new EmissionException("No body is open and there is nothing to write this into.");

    private CilInstructionCollection Code => Body.Instructions;

    /// <summary>Gets the table that gives each host object a number. It is declared on first request.</summary>
    public HostHandles Handles => _handles ??= HostHandles.DeclaredIn(this);

    public MethodDefinition? Intern => _handles?.Interns;

    public void Supply(string name, IMethodDescriptor host)
    {
        if (name.Length == 0) throw new ArgumentException("A host call declares its name.", nameof(name));

        if (_supplied.ContainsKey(name))
            throw new EmissionException($"The host call '{name}' already has a callee.");

        _supplied[name] = _module.DefaultImporter.ImportMethod(host);
    }

    public IMethodDescriptor? Supplied(string name)
    {
        return _supplied.GetValueOrDefault(name);
    }

    /// <summary>
    ///     Returns a name for a declaration of this target's owner. It is chosen like the target's own names.
    /// </summary>
    public string NextName()
    {
        return CreateName();
    }

    /// <summary>
    /// Moves the methods past <see cref="MostMethods" /> out of the holder into holders of their own.
    /// </summary>
    public void Partition()
    {
        List<MethodDefinition> moving =
        [
            .. Holder.Methods
                .Where(method => !method.IsSpecialName && !method.IsRuntimeSpecialName && method.IsAssembly)
                .Skip(MostMethods)
        ];

        if (moving.Count == 0) return;

        foreach (var field in Holder.Fields.Where(field => field.IsPrivate))
            field.Attributes = (field.Attributes & ~FieldAttributes.FieldAccessMask) | FieldAttributes.Assembly;

        foreach (var method in Holder.Methods.Where(method => method.IsPrivate && !method.IsSpecialName))
            method.Attributes = (method.Attributes & ~MethodAttributes.MemberAccessMask) | MethodAttributes.Assembly;

        for (var from = 0; from < moving.Count; from += MostMethods)
        {
            var part = new TypeDefinition(
                Holder.Namespace,
                CreateName(),
                (Holder.Attributes & ~TypeAttributes.VisibilityMask) | TypeAttributes.NotPublic,
                Holder.BaseType);
            _module.TopLevelTypes.Add(part);
            _owned.Add(part);

            foreach (var method in moving.Skip(from).Take(MostMethods))
            {
                Holder.Methods.Remove(method);
                part.Methods.Add(method);
            }
        }
    }

    /// <summary>Declares a type of this target's owner based on a type the host already defines.</summary>
    public TypeDefinition Declaring(ITypeDefOrRef stands)
    {
        var type = new TypeDefinition(
            Holder.Namespace,
            CreateName(),
            TypeAttributes.NotPublic | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit,
            stands);

        _module.TopLevelTypes.Add(type);
        _owned.Add(type);

        return type;
    }

    public (int Bodies, int Bytes) Drop(IReadOnlySet<ApiMethod> routines)
    {
        var bodies = 0;
        var bytes = 0;
        foreach (var routine in routines)
        {
            var method = Realises(routine);

            // Keep instance and virtual members because the runtime can call them with no call that the walk sees.
            if (!method.IsStatic || method.IsVirtual) continue;

            bytes += method.CilMethodBody?.Instructions.Sum(instruction => instruction.Size) ?? 0;
            bodies++;

            method.DeclaringType?.Methods.Remove(method);
            _routines.Remove(routine);
            _order.Remove(routine);
            _methodNames.Remove(method);
            _sites.RemoveAll(site => site.Method == method);
        }

        return (bodies, bytes);
    }

    /// <summary>Returns the host member of a declared routine for a caller outside this emission.</summary>
    public MethodDefinition Expose(ApiMethod routine)
    {
        _calls.Root(routine);

        return Realises(routine);
    }

    /// <summary>Returns the host member one declared routine became.</summary>
    public MethodDefinition Realises(ApiMethod routine)
    {
        return _routines.TryGetValue(routine, out var method)
            ? method
            : throw new EmissionException($"{routine} was not declared as a routine of this target.");
    }

    public string? GetImplemented(MethodDefinition body)
    {
        return _methodNames.GetValueOrDefault(body);
    }

    /// <summary>Records what one body of this target implements. A part cut from it reads this.</summary>
    public void Current(MethodDefinition body, string stands)
    {
        _methodNames[body] = stands;
    }

    public void Qualifying(int? slot)
    {
        if (slot is { } stated && stated < 0)
            throw new EmissionException($"A slot number cannot be negative and {stated} is.");

        _qualifying = slot;
    }

    public bool Isolates => _isolation is not null;

    /// <summary>Gets the key words of this engine and creates them on first access.</summary>
    public KeyWords? Keys => _opensKeyWords?.Value;

    /// <summary>Sets how the key words of this engine are created. Creation is deferred until first use.</summary>
    public void OpensKeyWords(Func<KeyWords?> opens)
    {
        _opensKeyWords = new Lazy<KeyWords?>(opens);
    }

    public bool HasClauses => true;

    public void Serving(Requirement? requirement)
    {
        _serving = requirement;
    }

    public ApiState DeclareState(string name, MeaningType type)
    {
        return Hold(new ApiState(RefusedTwice(name), type, null), false);
    }

    public ApiState DeclareExtent(string name, MeaningType type, int locations)
    {
        if (!Scatters(type)) return Hold(new ApiState(RefusedTwice(name), type, locations), false);

        var state = Hold(new ApiState(RefusedTwice(name), type, CellScatter.RoundToGroups(locations)), false);
        _scattered.Add(state);

        return state;
    }

    public ApiState DeclareExchanged(string name, int locations)
    {
        var state = Hold(new ApiState(RefusedTwice(name), WordMasks.Word, locations), false, true);
        if (_paged.Contains(state))
            throw new EmissionException($"{state} is exchanged and a run changed by an exchange is kept whole.");

        _exchanged.Add(state);

        return state;
    }

    public ApiState DeclareClaimedRun(string name, MeaningType type, int locations)
    {
        var state = Hold(new ApiState(RefusedTwice(name), type, locations), true);
        _claimedRuns.Add(state);

        return state;
    }

    public ApiState DeclareSetOnce(string name, MeaningType type)
    {
        var state = Hold(new ApiState(RefusedTwice(name), type, null), true);
        _laidOnce.Add(state);

        return state;
    }

    public void BoundRun(ApiState run, ApiState reach)
    {
        if (!run.Addressed || reach.Addressed || !_holds.Contains(run) || !_holds.Contains(reach))
            throw new EmissionException($"{run} is bounded by {reach} that is not a location of this target.");

        if (!_reaches.TryAdd(run, reach))
            throw new EmissionException($"{run} is bounded already.");

        // A block copies this run up to what was reached and a swapped number may lie behind that.
        _scattered.Remove(run);
    }

    public ApiMethod DeclareRoutine(string name, MeaningType? result, IReadOnlyList<MeaningType> parameters)
    {
        var entry = new ApiMethod(RefusedTwice(name), false, result, parameters);

        TypeSignature[] signature = [.. entry.Parameters.Select(Signature)];
        var method = new MethodDefinition(
            _nameGenerator.Traceable ? CreateName(entry.Name) : CreateName(),
            EngineAccess.Member,
            MethodSignature.CreateStatic(ReturnType(result), signature));

        Holder.Methods.Add(method);
        _routines[entry] = method;
        _methodNames[method] = entry.Name;
        _order.Add(entry);

        return entry;
    }

    public ApiMethod DeclareHostCall(string name, MeaningType? result, IReadOnlyList<MeaningType> parameters)
    {
        var crossed = Qualified(name);
        if (!_supplied.TryGetValue(crossed, out var host))
            throw new EmissionException(
                $"No callee was supplied for the host call '{crossed}' and this target cannot take it.");

        foreach (var taken in _hostCalls.Keys)
            if (string.Equals(taken.Name, crossed, StringComparison.Ordinal))
                throw new EmissionException($"The host call '{crossed}' is already declared by this target.");

        var entry = new ApiMethod(crossed, true, result, parameters);
        AssertMatchesHost(entry, host);
        _hostCalls[entry] = host;
        _crossed.Add(entry);

        return entry;
    }

    public IReadOnlyList<MeaningValue> Begin(ApiMethod routine)
    {
        if (_body is not null)
            throw new EmissionException($"{_body.Routine} is open and {routine} cannot be.");

        var method = Realises(routine);
        if (method.CilMethodBody is not null)
            throw new EmissionException($"{routine} already contains a body.");

        _body = new EmittedBody(routine);
        _method = new CilMethodBody();
        method.CilMethodBody = _method;
        _method.InitializeLocals = true;
        _locals.Clear();
        _constants.Clear();
        _splits.Clear();
        _stated.Clear();
        _numbers.Clear();
        _arguments.Clear();
        _labelInstructions.Clear();
        _allocated.Clear();
        _released.Clear();
        _protectedFrom = -1;
        _receivedFrom = -1;
        _filteredFrom = -1;
        _cleanupFrom = -1;
        _clauseFrom = -1;
        _past = null;
        _cleanupPast = null;

        List<MeaningValue> received = [];
        if (_memberOf.TryGetValue(routine, out var face)) Received(face, method, received);

        for (var at = 0; at < method.Parameters.Count; at++)
        {
            var value = new MeaningValue(
                _minted++, LifetimeClass.Activation, routine.Parameters[received.Count]);

            _arguments[value] = method.Parameters[at];
            received.Add(value);
        }

        return received;
    }

    public void End()
    {
        Open.Close();

        Code.CalculateOffsets();
        Body.SortExceptionHandlers(false);
        Code.OptimizeMacros();

        _body = null;
        _method = null;
    }

    public void Withdraw(ApiMethod routine)
    {
        var method = Realises(routine);
        if (_body is { } open)
        {
            if (open.Routine != routine)
                throw new EmissionException($"{open.Routine} is open and {routine} cannot be withdrawn here.");

            _body = null;
            _method = null;
        }

        _sites.RemoveAll(site => site.Method == method);

        // A routine that nothing wrote refuses by name instead of ending in a null reference. It is not a root because
        // the walk finds any call that could reach it.
        EngineRefusal.Refuses(this, method, EngineRefusal.NoRoutineBody);
    }

    public MeaningValue Relating(Func<MeaningValue> write)
    {
        var code = Code;
        var from = code.Count;
        var related = write();
        if (!ReferenceEquals(code, Code))
            throw new EmissionException("A store site's relation was written across two bodies.");

        for (var at = from; at < code.Count; at++) _related.Add(code[at]);

        return related;
    }

    public MeaningValue Constant(MeaningType type, long bits)
    {
        var value = new MeaningValue(_minted++, type, bits);
        _constants[value] = bits;

        return value;
    }

    public MeaningValue StatedConstant(MeaningType type, long bits, bool isNumber = false)
    {
        var value = Constant(type, bits);
        _stated.Add(value);
        if (isNumber) _numbers.Add(value);

        return value;
    }

    /// <summary>Gets whether a value taken from a location is kept as the two words that make it up.</summary>
    public bool SplitsValues { get; init; }

    /// <summary>Gets the number of places that read a split value itself and join its two words.</summary>
    public int JoinedSplits { get; private set; }

    public MeaningValue Split(MeaningValue masked, MeaningValue mask, ValueCode code = default)
    {
        if (!SplitsValues) return IEngineTarget.Join(this, masked, mask, code);

        var value = new MeaningValue(_minted++, LifetimeClass.Activation, WordMasks.Word);
        _splits[value] = new MaskedWord(masked, mask, code);

        return value;
    }

    public MaskedWord? PartsOf(MeaningValue value)
    {
        return _splits.TryGetValue(value, out var parts) ? parts : null;
    }

    public MeaningValue FrameWord()
    {
        if (!RunByClr) return Constant(WordMasks.Word, 0);

        Open.State();
        var anchor = new CilLocalVariable(Signature(WordMasks.Word));
        Body.LocalVariables.Add(anchor);
        Code.Add(new CilInstruction(CilOpCodes.Ldloca, anchor));
        Code.Add(new CilInstruction(CilOpCodes.Conv_U));
        Code.Add(new CilInstruction(CilOpCodes.Conv_U8));

        return Resolve(WordMasks.Word);
    }

    public MeaningValue Compute(MeaningEffect effect, MeaningType type, IReadOnlyList<MeaningValue> operands)
    {
        ComputedEffects.Assert(effect, type, operands);

        if (Folded(effect, type, operands) is { } word) return Constant(type, word);

        Open.State(ComputedEffects.Faults(effect));

        if (effect is MeaningEffect.Select) return Selected(type, operands);

        for (var at = 0; at < operands.Count; at++)
        {
            Load(operands[at]);

            if (at == 1 && effect is MeaningEffect.ShiftLeft or MeaningEffect.ShiftRight
                        && operands[at].Type.Bits > 32)
                Code.Add(new CilInstruction(CilOpCodes.Conv_I4));
        }

        Code.Add(new CilInstruction(effect is MeaningEffect.Convert
            ? Converting(type, operands[0].Type)
            : Computing(effect, operands[0].Type)));

        return Resolve(type);
    }

    public MeaningValue Compare(MeaningRelation relation, MeaningValue left, MeaningValue right)
    {
        ComputedEffects.AssertComparable(relation, left, right);
        Open.State();

        Load(left);
        Load(right);

        var unsigned = !left.Type.IsSigned && !left.Type.IsFloating;
        var unordered = left.Type.IsFloating;
        switch (relation)
        {
            case MeaningRelation.Equal:
                Code.Add(new CilInstruction(CilOpCodes.Ceq));
                break;

            case MeaningRelation.NotEqual:
                Code.Add(new CilInstruction(CilOpCodes.Ceq));
                Negate();
                break;

            case MeaningRelation.Less:
                Code.Add(new CilInstruction(unsigned ? CilOpCodes.Clt_Un : CilOpCodes.Clt));
                break;

            case MeaningRelation.Greater:
                Code.Add(new CilInstruction(unsigned ? CilOpCodes.Cgt_Un : CilOpCodes.Cgt));
                break;

            case MeaningRelation.LessOrEqual:
                Code.Add(new CilInstruction(unsigned || unordered ? CilOpCodes.Cgt_Un : CilOpCodes.Cgt));
                Negate();
                break;

            case MeaningRelation.GreaterOrEqual:
                Code.Add(new CilInstruction(unsigned || unordered ? CilOpCodes.Clt_Un : CilOpCodes.Clt));
                Negate();
                break;

            default:
                throw new EmissionException($"No host comparison returns {relation}.");
        }

        return Resolve(MeaningType.Flag);
    }

    public MeaningValue Read(ApiState state, MeaningValue? at = null)
    {
        if (at is not null) at = Whole(at);
        var field = FieldFor(state);
        state.AssertAddressed(at);
        Open.State();

        var from = Code.Count;
        Code.Add(new CilInstruction(CilOpCodes.Ldsfld, field));
        if (at is not null)
        {
            Index(at, _paged.Contains(state));
            if (_paged.Contains(state))
            {
                Code.Add(new CilInstruction(CilOpCodes.Call, PagedAccess(false, state.Type)));
            }
            else if (_exchanged.Contains(state))
            {
                Code.Add(new CilInstruction(CilOpCodes.Ldelema, Signature(state.Type).ToTypeDefOrRef()));
                Code.Add(new CilInstruction(CilOpCodes.Volatile));
                Code.Add(new CilInstruction(CilOpCodes.Ldind_I8));
            }
            else
            {
                Code.Add(new CilInstruction(Reading(state.Type)));
            }
        }

        Sited(state, from, false);

        return Resolve(state.Type);
    }

    public void Write(ApiState state, MeaningValue value, MeaningValue? at = null)
    {
        // An isolated location is reached by rewriting the instructions of its site. Each of those loads one word.
        value = Whole(value);
        if (at is not null) at = Whole(at);
        var field = FieldFor(state);
        state.AssertAddressed(at);
        state.AssertStorable(value);
        if (_exchanged.Contains(state))
            throw new EmissionException($"{state} is changed by an exchange alone but this writes it.");

        Open.State();

        var from = Code.Count;
        if (at is null)
        {
            Load(value);
            Code.Add(new CilInstruction(CilOpCodes.Stsfld, field));
            Sited(state, from, true);

            return;
        }

        Code.Add(new CilInstruction(CilOpCodes.Ldsfld, field));
        Index(at, _paged.Contains(state));
        Load(value);
        if (_paged.Contains(state)) Code.Add(new CilInstruction(CilOpCodes.Call, PagedAccess(true, state.Type)));
        else Code.Add(new CilInstruction(Writing(state.Type)));
        Sited(state, from, true);
    }

    public MeaningValue Exchange(ApiState state, MeaningValue at, MeaningValue expected, MeaningValue replacement)
    {
        (at, expected, replacement) = (Whole(at), Whole(expected), Whole(replacement));
        var field = FieldFor(state);
        if (!_exchanged.Contains(state))
            throw new EmissionException($"{state} was not declared exchanged and nothing exchanges it.");

        state.AssertStorable(expected);
        state.AssertStorable(replacement);
        Open.State();

        var word = Signature(state.Type);
        var exchanges = _module.DefaultImporter.ImportMethod(
            typeof(Interlocked).GetMethod(
                nameof(Interlocked.CompareExchange),
                [typeof(ulong).MakeByRefType(), typeof(ulong), typeof(ulong)])
            ?? throw new EmissionException("The host has no exchange of a value."));

        Code.Add(new CilInstruction(CilOpCodes.Ldsfld, field));
        Index(at, false);
        Code.Add(new CilInstruction(CilOpCodes.Ldelema, word.ToTypeDefOrRef()));
        Load(replacement);
        Load(expected);
        Code.Add(new CilInstruction(CilOpCodes.Call, exchanges));

        return Resolve(state.Type);
    }

    public MeaningValue Allocate(MeaningValue where)
    {
        ComputedEffects.AssertAddresses(MeaningEffect.Allocate, where);
        Open.State();

        Load(where);

        var allocated = new MeaningValue(_minted++, LifetimeClass.Dynamic, where.Type);
        Settle(allocated);
        _allocated.Add(allocated);

        return allocated;
    }

    public void Release(MeaningValue allocated)
    {
        if (!_allocated.Remove(allocated))
            throw new EmissionException(
                $"This body cannot free value {allocated.Id} because it did not allocate it.");

        Open.State();

        Push(allocated.Type, 0);
        Code.Add(new CilInstruction(CilOpCodes.Stloc, _locals[allocated]));
        _released.Add(allocated);
    }

    public MeaningValue? Call(ApiMethod entry, IReadOnlyList<MeaningValue> arguments)
    {
        var called = Called(entry);
        entry.AssertAccepts(arguments);
        Open.State(canFault: true);
        _calls.Record(CurrentRoutine, entry);

        foreach (var argument in arguments)
            Load(argument);

        Code.Add(new CilInstruction(CilOpCodes.Call, called));

        return entry.Result is { } result ? Resolve(result) : null;
    }

    /// <summary>Calls a routine the first time control arrives anywhere and lets every later arrival past.</summary>
    public void Once(ApiState guard, ApiMethod initializes)
    {
        var field = FieldFor(guard);
        if (guard.Addressed) throw new EmissionException($"{guard} is a run but a guard is one location.");
        if (Signature(guard.Type).ElementType is not ElementType.U8)
            throw new EmissionException($"{guard} does not hold a value and a guard is exchanged as one.");

        if (Open.Protecting || Open.Receiving)
            throw new EmissionException("A guard is written outside a protected run and outside a receiver.");

        Open.State(canFault: true);
        _calls.Record(CurrentRoutine, initializes);
        _laidOnce.Add(guard);

        var importer = _module.DefaultImporter;
        var word = typeof(ulong);
        var exchanges = importer.ImportMethod(
            typeof(Interlocked).GetMethod(nameof(Interlocked.CompareExchange), [word.MakeByRefType(), word, word])
            ?? throw new EmissionException("The host has no exchange of a value."));

        var spins = importer.ImportMethod(
            typeof(Thread).GetMethod(nameof(Thread.SpinWait), [typeof(int)])
            ?? throw new EmissionException("The host has no spin."));

        var done = new CilInstruction(CilOpCodes.Nop);
        var waits = new CilInstruction(CilOpCodes.Ldc_I4, Spins);

        Code.Add(new CilInstruction(CilOpCodes.Volatile));
        Code.Add(new CilInstruction(CilOpCodes.Ldsfld, field));
        Code.Add(new CilInstruction(CilOpCodes.Ldc_I8, Done));
        Code.Add(new CilInstruction(CilOpCodes.Beq, new CilInstructionLabel(done)));
        Code.Add(new CilInstruction(CilOpCodes.Ldsflda, field));
        Code.Add(new CilInstruction(CilOpCodes.Ldc_I8, WriteKind));
        Code.Add(new CilInstruction(CilOpCodes.Ldc_I8, 0L));
        Code.Add(new CilInstruction(CilOpCodes.Call, exchanges));
        Code.Add(new CilInstruction(CilOpCodes.Brtrue, new CilInstructionLabel(waits)));

        Call(initializes, []);

        Code.Add(new CilInstruction(CilOpCodes.Ldc_I8, Done));
        Code.Add(new CilInstruction(CilOpCodes.Volatile));
        Code.Add(new CilInstruction(CilOpCodes.Stsfld, field));
        Code.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(done)));

        Code.Add(waits);
        Code.Add(new CilInstruction(CilOpCodes.Call, spins));
        Code.Add(new CilInstruction(CilOpCodes.Volatile));
        Code.Add(new CilInstruction(CilOpCodes.Ldsfld, field));
        Code.Add(new CilInstruction(CilOpCodes.Ldc_I8, Done));
        Code.Add(new CilInstruction(CilOpCodes.Bne_Un, new CilInstructionLabel(waits)));
        Code.Add(done);
    }

    public void Return(MeaningValue? value)
    {
        Open.AssertOutsideReceiver("answers");
        Open.Routine.AssertReturns(value);
        Open.State();

        if (value is not null) Load(value);

        Code.Add(new CilInstruction(CilOpCodes.Ret));
        Open.Left();
    }

    public void Raise(MeaningValue fault)
    {
        if (!fault.Type.IsReference)
            throw new EmissionException("A fault is a reference but this one is not.");

        Open.AssertMayRaise();
        Open.State(canFault: true);

        Load(fault);
        Code.Add(new CilInstruction(CilOpCodes.Throw));
        Open.Left();
    }

    public EngineLabel Label()
    {
        var label = Open.Label();
        _labelInstructions[label] = new CilInstruction(CilOpCodes.Nop);

        return label;
    }

    public void Mark(EngineLabel destination)
    {
        Open.Place(destination);
        Code.Add(_labelInstructions[destination]);
    }

    public void GoTo(EngineLabel destination)
    {
        Open.AssertOwn(destination);
        Open.AssertOpen();

        Code.Add(new CilInstruction(Leaving(), GetLabel(destination)));
        Open.Left();
    }

    public void GoToWhen(MeaningValue condition, bool whenSet, EngineLabel destination)
    {
        ComputedEffects.AssertIsInteger(MeaningEffect.Select, condition);
        Open.AssertOwn(destination);
        Open.AssertOpen();

        if (!Open.Protecting && !Open.Receiving)
        {
            Load(condition);
            Code.Add(new CilInstruction(
                whenSet ? CilOpCodes.Brtrue : CilOpCodes.Brfalse, GetLabel(destination)));

            return;
        }

        var carryOn = new CilInstruction(CilOpCodes.Nop);
        Load(condition);
        Code.Add(new CilInstruction(
            whenSet ? CilOpCodes.Brfalse : CilOpCodes.Brtrue, new CilInstructionLabel(carryOn)));
        Code.Add(new CilInstruction(CilOpCodes.Leave, GetLabel(destination)));
        Code.Add(carryOn);
    }

    public void Protect()
    {
        Open.Protect();
        _protectedFrom = Code.Count;
        _past = Label();
    }

    public MeaningValue Accept()
    {
        if (!Open.Protecting)
            throw new EmissionException("No protected run is open and no receiver can take a fault from one.");

        if (Open.Reachable)
        {
            Open.AssertOpen();
            Code.Add(new CilInstruction(CilOpCodes.Leave, GetLabel(_past!)));
        }

        _receivedFrom = Code.Count;
        Open.Accept();
        Open.State();

        var fault = new MeaningValue(_minted++, LifetimeClass.Activation, MeaningType.Reference);
        Settle(fault);

        return fault;
    }

    public void Accepted()
    {
        if (!Open.Receiving)
            throw new EmissionException("No receiver is open to close.");

        var past = _past!;
        if (Open.Reachable) Code.Add(new CilInstruction(CilOpCodes.Leave, GetLabel(past)));

        Open.Accepted();
        Mark(past);

        Body.ExceptionHandlers.Add(
            _filteredFrom >= 0
                ? new CilExceptionHandler
                {
                    HandlerType = CilExceptionHandlerType.Filter,
                    TryStart = new CilInstructionLabel(Code[_protectedFrom]),
                    TryEnd = new CilInstructionLabel(Code[_filteredFrom]),
                    FilterStart = new CilInstructionLabel(Code[_filteredFrom]),
                    HandlerStart = new CilInstructionLabel(Code[_receivedFrom]),
                    HandlerEnd = GetLabel(past)
                }
                : new CilExceptionHandler
                {
                    HandlerType = CilExceptionHandlerType.Exception,
                    TryStart = new CilInstructionLabel(Code[_protectedFrom]),
                    TryEnd = new CilInstructionLabel(Code[_receivedFrom]),
                    HandlerStart = new CilInstructionLabel(Code[_receivedFrom]),
                    HandlerEnd = GetLabel(past),
                    ExceptionType = Signature(MeaningType.Reference).ToTypeDefOrRef()
                });

        _protectedFrom = -1;
        _receivedFrom = -1;
        _filteredFrom = -1;
        _past = null;
    }

    public MeaningValue OpenFilter()
    {
        if (!Open.Protecting)
            throw new EmissionException("No protected run is open and no filter can decide on a fault from one.");

        if (Open.Reachable)
        {
            Open.AssertOpen();
            Code.Add(new CilInstruction(CilOpCodes.Leave, GetLabel(_past!)));
        }

        _filteredFrom = Code.Count;
        Open.OpenFilter();
        var thrown = new MeaningValue(_minted++, LifetimeClass.Activation, MeaningType.Reference);
        Settle(thrown);

        return thrown;
    }

    public MeaningValue CloseFilter(MeaningValue verdict)
    {
        if (!Open.Filtering) throw new EmissionException("No filter is open to give a verdict.");

        Open.AssertReachable();
        Load(verdict);
        Code.Add(new CilInstruction(CilOpCodes.Endfilter));
        Open.CloseFilter();

        _receivedFrom = Code.Count;
        var fault = new MeaningValue(_minted++, LifetimeClass.Activation, MeaningType.Reference);
        Settle(fault);

        return fault;
    }

    public void TryClause()
    {
        Open.TryClause();
        _cleanupPast = Label();
        _cleanupFrom = Code.Count;
        Code.Add(new CilInstruction(CilOpCodes.Nop));
    }

    public void OpenClause()
    {
        if (!Open.Cleaning) throw new EmissionException("No run with a clause is open and no clause can follow it.");

        if (Open.Reachable) Code.Add(new CilInstruction(CilOpCodes.Leave, GetLabel(_cleanupPast!)));

        Open.OpenClause();
        _clauseFrom = Code.Count;
        Code.Add(new CilInstruction(CilOpCodes.Nop));
    }

    public void CloseClause()
    {
        if (!Open.InClause) throw new EmissionException("No clause is open to close.");

        Open.CloseClause();
        Code.Add(new CilInstruction(CilOpCodes.Endfinally));
        var past = _cleanupPast!;
        Mark(past);

        Body.ExceptionHandlers.Add(new CilExceptionHandler
        {
            HandlerType = CilExceptionHandlerType.Fault,
            TryStart = new CilInstructionLabel(Code[_cleanupFrom]),
            TryEnd = new CilInstructionLabel(Code[_clauseFrom]),
            HandlerStart = new CilInstructionLabel(Code[_clauseFrom]),
            HandlerEnd = GetLabel(past)
        });

        _cleanupFrom = -1;
        _clauseFrom = -1;
        _cleanupPast = null;
    }

    /// <summary>Returns the holder's initializer and declares one that only returns if none exists.</summary>
    internal MethodDefinition Initialising()
    {
        var initialiser = Holder.GetStaticConstructor();
        if (initialiser is not null) return initialiser;

        initialiser = MethodDefinition.CreateStaticConstructor(_module);
        initialiser.IsHideBySig = false;
        Holder.Methods.Add(initialiser);

        return initialiser;
    }

    private ApiState Hold(ApiState state, bool shared, bool whole = false)
    {
        _holds.Add(state);
        _declaredFor[state] = _serving;

        var signature = Signature(state.Type);
        var paged = state.Locations is { } many && UsesPages(state.Type, many, shared, whole);
        var held = state.Addressed
            ? paged ? signature.MakeSzArrayType().MakeSzArrayType() : signature.MakeSzArrayType()
            : signature;
        var field = new FieldDefinition(CreateName(), EngineAccess.Field, held);

        Holder.Fields.Add(field);
        _fields[state] = field;

        if (paged) _paged.Add(state);
        if (state.Locations is { } locations)
        {
            if (paged) SizePages(field, signature, locations);
            else Size(field, signature, locations);
        }

        return state;
    }

    private void Size(FieldDefinition field, TypeSignature element, int locations)
    {
        var code = Initialising().CilMethodBody!.Instructions;
        var at = code.Count - 1;
        code.Insert(at, new CilInstruction(CilOpCodes.Ldc_I4, locations));
        code.Insert(at + 1, new CilInstruction(CilOpCodes.Newarr, element.ToTypeDefOrRef()));
        code.Insert(at + 2, new CilInstruction(CilOpCodes.Stsfld, field));
    }

    private void Sited(ApiState state, int from, bool writes)
    {
        List<CilInstruction> written = [];
        for (var at = from; at < Code.Count; at++) written.Add(Code[at]);

        _sites.Add(new StateSite(Realises(Open.Routine), state, written, writes));
    }

    private string RefusedTwice(string name)
    {
        var declared = Qualified(name);
        if (!_declared.Add(declared))
            throw new EmissionException($"This target already declares '{declared}'.");

        return declared;
    }

    private string CreateName()
    {
        while (true)
        {
            var name = _nameGenerator.Of(_naming.Next());

            if (_names.Add(name)) return name;
        }
    }

    private string CreateName(string declared)
    {
        var name = declared;
        for (var at = 1; !_names.Add(name); at++) name = $"{declared}_{at}";

        return name;
    }

    private string Qualified(string name)
    {
        return _qualifying is { } slot ? SlotRun.Qualified(name, slot) : name;
    }

    private FieldDefinition FieldFor(ApiState state)
    {
        return _fields.TryGetValue(state, out var field)
            ? field
            : throw new EmissionException($"{state} was not declared by this target.");
    }

    private IMethodDescriptor Called(ApiMethod entry)
    {
        if (_hostCalls.TryGetValue(entry, out var host)) return host;
        if (_routines.TryGetValue(entry, out var routine)) return routine;

        throw new EmissionException($"{entry} was not declared by this target.");
    }

    private CilOpCode Leaving()
    {
        return Open.Protecting || Open.Receiving ? CilOpCodes.Leave : CilOpCodes.Br;
    }

    private ICilLabel GetLabel(EngineLabel destination)
    {
        return new CilInstructionLabel(_labelInstructions[destination]);
    }

    private MeaningValue Selected(MeaningType type, IReadOnlyList<MeaningValue> operands)
    {
        var otherwise = new CilInstruction(CilOpCodes.Nop);
        var chosen = new CilInstruction(CilOpCodes.Nop);

        Load(operands[0]);
        Code.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(otherwise)));
        Load(operands[1]);
        Code.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(chosen)));
        Code.Add(otherwise);
        Load(operands[2]);
        Code.Add(chosen);

        return Resolve(type);
    }

    /// <summary>Returns a value as one word and joins the two words of a split value.</summary>
    private MeaningValue Whole(MeaningValue value)
    {
        if (!_splits.ContainsKey(value)) return value;

        Load(value);

        return Resolve(value.Type);
    }

    private MeaningValue Resolve(MeaningType type)
    {
        var value = new MeaningValue(_minted++, LifetimeClass.Activation, type);
        Settle(value);

        return value;
    }

    private void Settle(MeaningValue value)
    {
        var local = new CilLocalVariable(Signature(value.Type));
        Body.LocalVariables.Add(local);
        _locals[value] = local;
        Code.Add(new CilInstruction(CilOpCodes.Stloc, local));
    }

    private void Negate()
    {
        Code.Add(new CilInstruction(CilOpCodes.Ldc_I4_0));
        Code.Add(new CilInstruction(CilOpCodes.Ceq));
    }

    private void Index(MeaningValue at, bool native)
    {
        if (!native && _constants.TryGetValue(at, out var bits) && bits is >= 0 and <= int.MaxValue)
        {
            Code.Add(new CilInstruction(CilOpCodes.Ldc_I4, (int)bits));
            if (_stated.Contains(at)) _statedLoads.Add(Code[^1]);

            return;
        }

        Load(at);
        if (at.Type.Bits > 32) Code.Add(new CilInstruction(CilOpCodes.Conv_I));
    }

    private void Load(MeaningValue value)
    {
        if (_released.Contains(value))
            throw new EmissionException($"Value {value.Id} was given up and nothing reaches it here.");

        if (_arguments.TryGetValue(value, out var parameter))
        {
            Code.Add(new CilInstruction(CilOpCodes.Ldarg, parameter));

            return;
        }

        if (_locals.TryGetValue(value, out var local))
        {
            Code.Add(new CilInstruction(CilOpCodes.Ldloc, local));

            return;
        }

        if (_splits.TryGetValue(value, out var parts))
        {
            JoinedSplits++;
            Load(parts.Masked);
            Load(parts.Mask!);
            Code.Add(new CilInstruction(CilOpCodes.Xor));
            if (parts.Code != ValueCode.None)
            {
                Push(WordMasks.Word, unchecked((long)parts.Code.Constant));
                Code.Add(new CilInstruction(parts.Code.Offsets ? CilOpCodes.Sub : CilOpCodes.Xor));
            }

            return;
        }

        if (_constants.TryGetValue(value, out var bits))
        {
            var from = Code.Count;
            Push(value.Type, bits);
            if (_stated.Contains(value))
                for (var at = from; at < Code.Count; at++)
                    if (Code[at].IsLdcI4() || Code[at].OpCode.Code is CilCode.Ldc_I8)
                    {
                        _statedLoads.Add(Code[at]);
                        if (_numbers.Contains(value)) _numberLoads.Add(Code[at]);
                    }

            return;
        }

        throw new EmissionException($"Value {value.Id} belongs to another body and this one does not contain it.");
    }

    private void Push(MeaningType type, long bits)
    {
        if (type.IsReference)
        {
            if (bits != 0)
                throw new EmissionException("A reference is fixed at nothing or at no number at all.");

            Code.Add(new CilInstruction(CilOpCodes.Ldnull));

            return;
        }

        if (type.IsFloating)
        {
            Code.Add(type.Bits == 32
                ? new CilInstruction(CilOpCodes.Ldc_R4, BitConverter.Int32BitsToSingle((int)bits))
                : new CilInstruction(CilOpCodes.Ldc_R8, BitConverter.Int64BitsToDouble(bits)));

            return;
        }

        Code.Add(type.Bits > 32
            ? new CilInstruction(CilOpCodes.Ldc_I8, bits)
            : new CilInstruction(CilOpCodes.Ldc_I4, (int)bits));
    }

    private TypeSignature ReturnType(MeaningType? result)
    {
        return result is null ? _module.CorLibTypeFactory.Void : Signature(result);
    }

    private TypeSignature Signature(MeaningType type)
    {
        var corlib = _module.CorLibTypeFactory;
        if (type.IsReference) return corlib.Object;
        if (type.IsFloating) return type.Bits == 32 ? corlib.Single : corlib.Double;

        return type.Bits switch
        {
            1 => corlib.Boolean,
            8 => type.IsSigned ? corlib.SByte : corlib.Byte,
            16 => type.IsSigned ? corlib.Int16 : corlib.UInt16,
            32 => type.IsSigned ? corlib.Int32 : corlib.UInt32,
            64 => type.IsSigned ? corlib.Int64 : corlib.UInt64,
            _ => throw new EmissionException($"No host type contains a value of {type.Bits} bits.")
        };
    }

    private long? Folded(MeaningEffect effect, MeaningType type, IReadOnlyList<MeaningValue> operands)
    {
        if (operands.Count is 0 or > 2) return null;
        if (type.Bits != 64 || operands[0].Type.Bits != 64 || operands[0].Type.IsFloating) return null;

        var words = new long[operands.Count];
        for (var at = 0; at < operands.Count; at++)
        {
            if (!_constants.TryGetValue(operands[at], out var stated)) return null;

            words[at] = stated;
        }

        if (operands.Count == 1) return effect is MeaningEffect.Complement ? ~words[0] : null;

        var by = (int)(words[1] & 63);

        return effect switch
        {
            MeaningEffect.Add => unchecked(words[0] + words[1]),
            MeaningEffect.Subtract => unchecked(words[0] - words[1]),
            MeaningEffect.Multiply => unchecked(words[0] * words[1]),
            MeaningEffect.And => words[0] & words[1],
            MeaningEffect.Or => words[0] | words[1],
            MeaningEffect.Xor => words[0] ^ words[1],
            MeaningEffect.ShiftLeft => words[0] << by,
            MeaningEffect.ShiftRight => operands[0].Type.IsSigned
                ? words[0] >> by
                : unchecked((long)((ulong)words[0] >> by)),
            _ => null
        };
    }

    private static CilOpCode Computing(MeaningEffect effect, MeaningType operand)
    {
        var unsigned = !operand.IsSigned && !operand.IsFloating;

        return effect switch
        {
            MeaningEffect.Add => CilOpCodes.Add,
            MeaningEffect.Subtract => CilOpCodes.Sub,
            MeaningEffect.Multiply => CilOpCodes.Mul,
            MeaningEffect.Divide => unsigned ? CilOpCodes.Div_Un : CilOpCodes.Div,
            MeaningEffect.Remainder => unsigned ? CilOpCodes.Rem_Un : CilOpCodes.Rem,
            MeaningEffect.And => CilOpCodes.And,
            MeaningEffect.Or => CilOpCodes.Or,
            MeaningEffect.Xor => CilOpCodes.Xor,
            MeaningEffect.Complement => CilOpCodes.Not,
            MeaningEffect.ShiftLeft => CilOpCodes.Shl,
            MeaningEffect.ShiftRight => unsigned ? CilOpCodes.Shr_Un : CilOpCodes.Shr,
            _ => throw new EmissionException($"No host instruction returns {effect}.")
        };
    }

    private static CilOpCode Converting(MeaningType type, MeaningType source)
    {
        if (type.IsFloating) return type.Bits == 32 ? CilOpCodes.Conv_R4 : CilOpCodes.Conv_R8;

        var extendsSigned = source.IsFloating || source.IsReference ? type.IsSigned : source.IsSigned;

        return type.Bits switch
        {
            8 => type.IsSigned ? CilOpCodes.Conv_I1 : CilOpCodes.Conv_U1,
            16 => type.IsSigned ? CilOpCodes.Conv_I2 : CilOpCodes.Conv_U2,
            32 => type.IsSigned ? CilOpCodes.Conv_I4 : CilOpCodes.Conv_U4,
            64 => extendsSigned ? CilOpCodes.Conv_I8 : CilOpCodes.Conv_U8,
            _ => throw new EmissionException($"No host conversion returns {type.Bits} bits.")
        };
    }

    private static CilOpCode Reading(MeaningType type)
    {
        if (type.IsReference) return CilOpCodes.Ldelem_Ref;
        if (type.IsFloating) return type.Bits == 32 ? CilOpCodes.Ldelem_R4 : CilOpCodes.Ldelem_R8;

        return type.Bits switch
        {
            1 => CilOpCodes.Ldelem_U1,
            8 => type.IsSigned ? CilOpCodes.Ldelem_I1 : CilOpCodes.Ldelem_U1,
            16 => type.IsSigned ? CilOpCodes.Ldelem_I2 : CilOpCodes.Ldelem_U2,
            32 => type.IsSigned ? CilOpCodes.Ldelem_I4 : CilOpCodes.Ldelem_U4,
            64 => CilOpCodes.Ldelem_I8,
            _ => throw new EmissionException($"No host read returns {type.Bits} bits of a run.")
        };
    }

    private static CilOpCode Writing(MeaningType type)
    {
        if (type.IsReference) return CilOpCodes.Stelem_Ref;
        if (type.IsFloating) return type.Bits == 32 ? CilOpCodes.Stelem_R4 : CilOpCodes.Stelem_R8;

        return type.Bits switch
        {
            1 or 8 => CilOpCodes.Stelem_I1,
            16 => CilOpCodes.Stelem_I2,
            32 => CilOpCodes.Stelem_I4,
            64 => CilOpCodes.Stelem_I8,
            _ => throw new EmissionException($"No host write stores {type.Bits} bits in a run.")
        };
    }

    private static void AssertMatchesHost(ApiMethod entry, IMethodDescriptor host)
    {
        var signature = host.Signature
            ?? throw new EmissionException($"The callee of {entry} declares no signature.");

        if (signature.HasThis)
            throw new EmissionException($"The callee of {entry} is reached through a receiver.");

        if (signature.ParameterTypes.Count != entry.Parameters.Count)
            throw new EmissionException(
                $"The callee of {entry} receives {signature.ParameterTypes.Count} values and the host call "
                + $"declares {entry.Parameters.Count}.");

        var returnsValue = !signature.ReturnType.IsVoid();
        var stated = entry.Result is not null;
        if (returnsValue != stated)
            throw new EmissionException(
                returnsValue
                    ? $"The callee of {entry} returns a value and the host call returns none."
                    : $"The callee of {entry} returns nothing and the host call returns a value.");
    }
}
