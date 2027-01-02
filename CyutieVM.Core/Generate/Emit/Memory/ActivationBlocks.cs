using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Generate.Emit.Memory;

/// <summary>Declares the block an entry claims and the members that claim, release and copy one.</summary>
internal sealed class ActivationBlocks
{
    /// <summary>The name of the callee an entry reaches after the engine has opened.</summary>
    public const string OpenSideName = "blockOpened";

    public const int PageShift = 12;

    public const int PageSize = 1 << PageShift;

    private const ulong Domain = 0x42_4C_4F_43_4B_4F_52_44UL;

    private const string Constructor = ".ctor";

    private readonly ModuleDefinition _module;
    private readonly IlTarget _target;
    private readonly BlockClaim _claim;
    private readonly TypeDefinition _type;
    private readonly MethodDefinition _made;
    private readonly Dictionary<ApiState, FieldDefinition> _fields = new();
    private readonly List<(FieldDefinition Field, TypeSignature Element, int? Locations)> _declaredFields = [];
    private readonly HashSet<FieldDefinition> _paged = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<FieldDefinition, FieldDefinition> _listings = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<FieldDefinition> _spaced = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<FieldDefinition, FieldDefinition> _reaching = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<FieldDefinition, SortedSet<int>> _kept = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<MethodDefinition, MethodDefinition> _entering = new();
    private readonly Dictionary<MethodDefinition, MethodDefinition> _joining = new();
    private readonly FieldDefinition _shallower;
    private readonly FieldDefinition? _deeper;
    private readonly FieldDefinition? _inUse;
    private readonly FieldDefinition _tops;
    private readonly EngineSpinLock _topping;
    private readonly MethodDefinition _gets;
    private readonly MethodDefinition _sets;
    private readonly FieldDefinition _template;
    private readonly FieldDefinition _opener;
    private readonly EngineSpinLock _gate;
    private readonly FieldDefinition? _nextFree;
    private readonly FieldDefinition? _pool;
    private readonly EngineSpinLock? _pooling;
    private readonly MethodDefinition _makes;
    private readonly MethodDefinition _copies;
    private readonly MethodDefinition _fills;
    private readonly MethodDefinition _current;
    private readonly MethodDefinition _claims;
    private readonly MethodDefinition _releases;
    private readonly MethodDefinition _keepsResult;
    private readonly HashSet<MethodDefinition> _returningReferences = new(ReferenceEqualityComparer.Instance);
    private readonly MethodDefinition? _resets;
    private ManagedHeap? _heap;
    private HiddenBlockWords? _hidden;
    private FieldDefinition? _standing;
    private MethodDefinition? _standingNow;
    private MethodDefinition? _parks;
    private MethodDefinition? _unparks;

    private ActivationBlocks(
        IlTarget target,
        IsolationShape shape,
        IReadOnlyList<(ApiState State, TypeSignature Element, int? Locations)> held,
        IReadOnlySet<ApiState> spaces,
        IReadOnlySet<ApiState> pages,
        IReadOnlyDictionary<ApiState, ApiState> reaching)
    {
        _target = target;
        _module = target.Holder.DeclaringModule
                  ?? throw new EmissionException("This target's holder belongs to no module.");
        _claim = shape.Claim;

        var corlib = _module.CorLibTypeFactory;
        _type = target.Declaring(corlib.Object.ToTypeDefOrRef());
        Block = _type.ToTypeSignature();

        List<(ApiState State, TypeSignature Element, int? Locations)> ordered = [.. held];
        var words = new WordStream(shape.Order, Domain);
        for (var at = ordered.Count - 1; at > 0; at--)
        {
            var with = (int)(words.Next() % (ulong)(at + 1));
            (ordered[at], ordered[with]) = (ordered[with], ordered[at]);
        }

        foreach (var (state, element, locations) in ordered)
        {
            var isPaged = locations is not null && (spaces.Contains(state) || pages.Contains(state));
            var field = new FieldDefinition(
                target.NextName(),
                FieldAttributes.Assembly,
                locations is null
                    ? element
                    : isPaged ? element.MakeSzArrayType().MakeSzArrayType() : element.MakeSzArrayType());

            _type.Fields.Add(field);
            _fields[state] = field;
            _declaredFields.Add((field, element, locations));
            if (isPaged) _paged.Add(field);
            if (isPaged && spaces.Contains(state)) _spaced.Add(field);
        }

        foreach (var (pagedField, _, _) in _declaredFields)
        {
            if (!_paged.Contains(pagedField)) continue;

            var listing = new FieldDefinition(target.NextName(), FieldAttributes.Assembly, corlib.Int32.MakeSzArrayType());
            _type.Fields.Add(listing);
            _listings[pagedField] = listing;
        }

        foreach (var (run, reach) in reaching)
            if (_fields.TryGetValue(run, out var runField) && _fields.TryGetValue(reach, out var reachField))
                _reaching[runField] = reachField;

        _shallower = Instance(Block);
        if (_claim is BlockClaim.Stacked)
        {
            _deeper = Instance(Block);
            _inUse = Instance(corlib.Int32);
        }

        if (_claim is BlockClaim.Pooled) _nextFree = Instance(Block);

        _tops = Shared(Block.MakeSzArrayType());
        _topping = EngineSpinLock.Declare(target);

        _template = Shared(Block);
        _opener = Shared(Block);
        _gate = EngineSpinLock.Declare(target);
        if (_claim is BlockClaim.Pooled)
        {
            _pool = Shared(Block);
            _pooling = EngineSpinLock.Declare(target);
        }

        _made = new MethodDefinition(
            Constructor,
            MethodAttributes.Assembly | MethodAttributes.HideBySig | MethodAttributes.SpecialName
            | MethodAttributes.RuntimeSpecialName,
            MethodSignature.CreateInstance(corlib.Void));

        _type.Methods.Add(_made);

        _makes = Member(Block);
        _copies = Member(corlib.Void, Block, Block);
        _fills = Member(corlib.Void, Block, Block);
        _current = Member(Block);
        _gets = Member(Block);
        _sets = Member(corlib.Void, Block);
        _claims = Member(Block);
        _releases = Member(corlib.Void, Block);
        _keepsResult = Member(corlib.Void, corlib.Int64);
        if (_claim is BlockClaim.Stacked or BlockClaim.Pooled) _resets = Member(corlib.Void, Block);
    }

    public TypeSignature Block { get; }

    /// <summary>Gets the member that returns the thread's innermost block or <c>null</c>.</summary>
    public MethodDefinition Current => _current;

    public MethodDefinition? BlockState => _standingNow;

    public MethodDefinition? Parks => _parks;

    public MethodDefinition? Unparks => _unparks;

    /// <summary>Gets the gate that guards each member that writes a location every entry shares.</summary>
    public EngineSpinLock Gate => _gate;

    /// <summary>Gets every member that claims, makes, copies, parks or gives back a block.</summary>
    public IReadOnlyList<MethodDefinition> Machinery
    {
        get
        {
            List<MethodDefinition> members =
            [
                _made, _makes, _copies, _fills, _current, _gets, _sets, _claims, _releases, _keepsResult,
                _gate.Enters, _gate.Exits, _topping.Enters, _topping.Exits
            ];

            if (_pooling is not null) members.AddRange([_pooling.Enters, _pooling.Exits]);
            if (_resets is not null) members.Add(_resets);
            if (_standingNow is not null) members.Add(_standingNow);
            if (_parks is not null) members.Add(_parks);
            if (_unparks is not null) members.Add(_unparks);

            return members;
        }
    }

    /// <summary>Declares a block with one copy of each location and the members that reach it.</summary>
    public static ActivationBlocks Declared(
        IlTarget target,
        IsolationShape shape,
        IReadOnlyList<(ApiState State, TypeSignature Element, int? Locations)> held,
        IReadOnlySet<ApiState>? spaces = null,
        IReadOnlyDictionary<ApiState, ApiState>? reaching = null,
        IReadOnlySet<ApiState>? pages = null)
    {
        return new ActivationBlocks(
            target,
            shape,
            held,
            spaces ?? new HashSet<ApiState>(),
            pages ?? new HashSet<ApiState>(),
            reaching ?? new Dictionary<ApiState, ApiState>());
    }

    /// <summary>Registers every claimed block with a collected heap and declares the parking members.</summary>
    public void Collects(ManagedHeap heap)
    {
        if (_heap is not null) throw new EmissionException("These blocks are registered with a heap already.");

        _heap = heap;
        _standing = Instance(heap.Cloned.StateSignature);
        _standingNow = Member(heap.Cloned.StateSignature);
        _parks = Member(_module.CorLibTypeFactory.Void);
        _unparks = Member(_module.CorLibTypeFactory.Void);
    }

    /// <summary>Writes one page of the space into every block for a position known at compile time.</summary>
    public void WritePage(ApiState space, int page)
    {
        var field = Holding(space);
        if (!_kept.TryGetValue(field, out var pages)) _kept[field] = pages = [];

        pages.Add(page);
    }

    public bool Contains(ApiState state)
    {
        return _fields.ContainsKey(state);
    }

    /// <summary>
    ///     Hides the words of every block from now on. Every member that reads or writes one has to be written by then.
    /// </summary>
    public void Hide(BlockWords kept, ulong order, IReadOnlyList<MethodDefinition> members)
    {
        HashSet<IFieldDescriptor> addressed =
        [
            .. members.SelectMany(member => member.CilMethodBody!.Instructions)
                .Where(instruction => instruction.OpCode.Code is CilCode.Ldflda)
                .Select(instruction => (IFieldDescriptor)instruction.Operand!)
        ];
        List<FieldDefinition> words =
        [
            .. _declaredFields
                .Where(one => one.Locations is null && one.Element.ElementType is ElementType.I8 or ElementType.U8)
                .Select(one => one.Field)
                .Where(field => !addressed.Contains(field))
        ];
        _hidden = HiddenBlockWords.Create(_target, _type, words, kept, order);
        _hidden.Replace(members, _made);
    }

    /// <summary>Returns the instruction that replaces the block on the stack with the value of a location.</summary>
    public CilInstruction Reading(ApiState state)
    {
        var field = Holding(state);

        return _hidden?.ReadOf(field) is { } read
            ? new CilInstruction(CilOpCodes.Call, read)
            : new CilInstruction(CilOpCodes.Ldfld, field);
    }

    /// <summary>Returns the block field for a location. Throws if no block contains it.</summary>
    public FieldDefinition Holding(ApiState state)
    {
        return _fields.TryGetValue(state, out var field)
            ? field
            : throw new EmissionException($"{state} is not in a block.");
    }

    /// <summary>
    ///     Records the routines that return a reference. Call this before any member that enters one is written.
    /// </summary>
    public void RecordReferenceResults(IEnumerable<MethodDefinition> routines)
    {
        if (_entering.Count > 0)
            throw new EmissionException("A routine was entered before the routines returning references were known.");

        _returningReferences.UnionWith(routines);
    }

    /// <summary>Returns a member with the routine's signature that claims a block and enters it.</summary>
    public MethodDefinition Entering(MethodDefinition routine)
    {
        if (_entering.TryGetValue(routine, out var made)) return made;

        var entering = CurrentRoutine(routine);
        var block = new CilLocalVariable(Block);
        var body = entering.CilMethodBody!;
        body.LocalVariables.Add(block);
        Forwarded(body.Instructions, entering, routine, block);

        // Only the block reaches the result and it is released before the host binds the object. Another thread's
        // collection could sweep the object in between.
        if (_returningReferences.Contains(routine))
        {
            var code = body.Instructions;
            code.Insert(code.Count - 1, new CilInstruction(CilOpCodes.Dup));
            code.Insert(code.Count - 1, new CilInstruction(CilOpCodes.Call, _keepsResult));
        }

        Claiming(entering, block);
        _entering[routine] = entering;

        return entering;
    }

    /// <summary>Returns a member with one routine's own signature that runs it in the block its thread holds.</summary>
    public MethodDefinition Joining(MethodDefinition routine)
    {
        if (_joining.TryGetValue(routine, out var made)) return made;

        var entering = Entering(routine);
        var joining = CurrentRoutine(routine);
        var block = new CilLocalVariable(Block);
        var body = joining.CilMethodBody!;
        body.LocalVariables.Add(block);

        var code = body.Instructions;
        var claims = new CilInstruction(CilOpCodes.Nop);
        code.Add(new CilInstruction(CilOpCodes.Call, _current));
        code.Add(new CilInstruction(CilOpCodes.Stloc, block));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, block));
        code.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(claims)));
        Forwarded(code, joining, routine, block);
        code.Add(claims);
        foreach (var parameter in joining.Parameters) code.Add(new CilInstruction(CilOpCodes.Ldarg, parameter));
        code.Add(new CilInstruction(CilOpCodes.Call, entering));
        code.Add(new CilInstruction(CilOpCodes.Ret));

        _joining[routine] = joining;

        return joining;
    }

    /// <summary>Wraps a member the host calls on an instance to claim a block into a local.</summary>
    public void Entered(MethodDefinition member, CilLocalVariable block)
    {
        Claiming(member, block);
    }

    /// <summary>Wraps a member to let only one thread at a time run any gated member.</summary>
    public void Gated(MethodDefinition method)
    {
        List<CilInstruction> prologue = [];
        if (_parks is not null) prologue.Add(new CilInstruction(CilOpCodes.Call, _parks));
        prologue.Add(new CilInstruction(CilOpCodes.Call, _gate.Enters));
        if (_unparks is not null) prologue.Add(new CilInstruction(CilOpCodes.Call, _unparks));

        EnclosedBody.Enclose(method, prologue, [new CilInstruction(CilOpCodes.Call, _gate.Exits)]);
    }

    /// <summary>Writes every member that reaches a block and the callee an entry calls once opened.</summary>
    public void Write(MethodDefinition opened)
    {
        WriteConstructor();
        WriteCopy(_copies, false);
        WriteCopy(_fills, true);
        WriteCreate();
        WriteTop();
        WriteCurrent();
        WriteClaim();
        WriteRelease();
        WriteKeepResult();
        WriteOpening(opened);
        if (_resets is not null) WriteReset();
        if (_heap is not null) WriteBlockState(_heap.Cloned);
    }

    private void Claiming(MethodDefinition member, CilLocalVariable block)
    {
        IReadOnlyList<CilInstruction> faulting = _claim is not BlockClaim.Stacked
            ? []
            : [new CilInstruction(CilOpCodes.Ldloc, block), new CilInstruction(CilOpCodes.Call, _resets!)];

        EnclosedBody.Enclose(
            member,
            [new CilInstruction(CilOpCodes.Call, _claims), new CilInstruction(CilOpCodes.Stloc, block)],
            faulting,
            [new CilInstruction(CilOpCodes.Ldloc, block), new CilInstruction(CilOpCodes.Call, _releases)]);
    }

    private FieldDefinition Instance(TypeSignature type)
    {
        var field = new FieldDefinition(_target.NextName(), FieldAttributes.Assembly, type);
        _type.Fields.Add(field);

        return field;
    }

    private FieldDefinition Shared(TypeSignature type)
    {
        var field = new FieldDefinition(_target.NextName(), EngineAccess.Field, type);
        _target.Holder.Fields.Add(field);

        return field;
    }

    private MethodDefinition Member(TypeSignature resultType, params TypeSignature[] takes)
    {
        var method = new MethodDefinition(
            _target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(resultType, takes));

        method.CilMethodBody = new CilMethodBody { InitializeLocals = true };
        _target.Holder.Methods.Add(method);

        return method;
    }

    private MethodDefinition CurrentRoutine(MethodDefinition routine)
    {
        var signature = routine.Signature
                        ?? throw new EmissionException($"'{routine.Name}' declares no signature.");

        if (signature.HasThis || signature.ParameterTypes.Count == 0)
            throw new EmissionException($"'{routine.Name}' does not take a block last.");

        var takes = signature.ParameterTypes.Take(signature.ParameterTypes.Count - 1).ToArray();

        return Member(signature.ReturnType, takes);
    }

    private static void Forwarded(
        CilInstructionCollection code, MethodDefinition from, MethodDefinition routine, CilLocalVariable block)
    {
        foreach (var parameter in from.Parameters) code.Add(new CilInstruction(CilOpCodes.Ldarg, parameter));

        code.Add(new CilInstruction(CilOpCodes.Ldloc, block));
        code.Add(new CilInstruction(CilOpCodes.Call, routine));
        code.Add(new CilInstruction(CilOpCodes.Ret));
    }

    private void WriteConstructor()
    {
        var body = new CilMethodBody { InitializeLocals = true };
        _made.CilMethodBody = body;
        var code = body.Instructions;
        var self = _made.Parameters.ThisParameter!;

        code.Add(new CilInstruction(CilOpCodes.Ldarg, self));
        code.Add(new CilInstruction(
            CilOpCodes.Call,
            new MemberReference(
                _module.CorLibTypeFactory.Object.ToTypeDefOrRef(),
                Constructor,
                MethodSignature.CreateInstance(_module.CorLibTypeFactory.Void))));

        foreach (var (field, element, locations) in _declaredFields)
        {
            if (locations is not { } count) continue;

            code.Add(new CilInstruction(CilOpCodes.Ldarg, self));
            if (_paged.Contains(field))
            {
                code.Add(new CilInstruction(CilOpCodes.Ldc_I4, (count + PageSize - 1) / PageSize));
                code.Add(new CilInstruction(CilOpCodes.Newarr, element.MakeSzArrayType().ToTypeDefOrRef()));
            }
            else
            {
                code.Add(new CilInstruction(CilOpCodes.Ldc_I4, count));
                code.Add(new CilInstruction(CilOpCodes.Newarr, element.ToTypeDefOrRef()));
            }

            code.Add(new CilInstruction(CilOpCodes.Stfld, field));
        }

        foreach (var (field, element, _) in _declaredFields)
        {
            if (!_spaced.Contains(field) || !_kept.TryGetValue(field, out var kept)) continue;

            foreach (var page in kept)
            {
                code.Add(new CilInstruction(CilOpCodes.Ldarg, self));
                code.Add(new CilInstruction(CilOpCodes.Ldfld, field));
                code.Add(new CilInstruction(CilOpCodes.Ldc_I4, page));
                code.Add(new CilInstruction(CilOpCodes.Ldc_I4, PageSize));
                code.Add(new CilInstruction(CilOpCodes.Newarr, element.ToTypeDefOrRef()));
                code.Add(new CilInstruction(CilOpCodes.Stelem_Ref));
            }
        }

        code.Add(new CilInstruction(CilOpCodes.Ret));
    }

    private void WriteCopy(MethodDefinition copies, bool fresh)
    {
        var body = copies.CilMethodBody!;
        var code = body.Instructions;
        var from = copies.Parameters[0];
        var into = copies.Parameters[1];
        var at = new CilLocalVariable(_module.CorLibTypeFactory.Int32);
        body.LocalVariables.Add(at);
        var runCopy = _module.DefaultImporter.ImportMethod(
            typeof(Array).GetMethod(nameof(Array.Copy), [typeof(Array), typeof(Array), typeof(int)])
            ?? throw new EmissionException("The host has no copy of one array's run into another."));

        Dictionary<FieldDefinition, CilLocalVariable> limits = new(ReferenceEqualityComparer.Instance);
        foreach (var (field, _, locations) in _declaredFields)
            if (locations is { } length && _reaching.TryGetValue(field, out var reach))
                limits[field] = WriteLimit(body, reach, length, from, into);

        foreach (var (field, element, locations) in _declaredFields)
        {
            if (locations is { } pageable && _paged.Contains(field))
            {
                WritePages(body, field, element, (pageable + PageSize - 1) / PageSize, from, into, fresh);

                continue;
            }

            // A CLR-run engine copies a run with one host copy up to the furthest place either block recorded. An
            // engine compiled again belongs to the level above and copies element by element.
            if (locations is { } whole && _target.RunByClr)
            {
                code.Add(new CilInstruction(CilOpCodes.Ldarg, from));
                code.Add(new CilInstruction(CilOpCodes.Ldfld, field));
                code.Add(new CilInstruction(CilOpCodes.Ldarg, into));
                code.Add(new CilInstruction(CilOpCodes.Ldfld, field));
                code.Add(Bound(limits, field, whole));
                code.Add(new CilInstruction(CilOpCodes.Call, runCopy));

                continue;
            }

            if (locations is { } held && fresh)
            {
                var word = new CilLocalVariable(element);
                body.LocalVariables.Add(word);
                var reading = new CilInstruction(CilOpCodes.Ldarg, from);
                var passed = new CilInstruction(CilOpCodes.Ldloc, at);
                var tests = new CilInstruction(CilOpCodes.Ldloc, at);
                var kind = element.ToTypeDefOrRef();
                code.Add(new CilInstruction(CilOpCodes.Ldc_I4_0));
                code.Add(new CilInstruction(CilOpCodes.Stloc, at));
                code.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(tests)));
                code.Add(reading);
                code.Add(new CilInstruction(CilOpCodes.Ldfld, field));
                code.Add(new CilInstruction(CilOpCodes.Ldloc, at));
                code.Add(new CilInstruction(CilOpCodes.Ldelem, kind));
                code.Add(new CilInstruction(CilOpCodes.Stloc, word));
                code.Add(new CilInstruction(CilOpCodes.Ldloc, word));
                code.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(passed)));
                code.Add(new CilInstruction(CilOpCodes.Ldarg, into));
                code.Add(new CilInstruction(CilOpCodes.Ldfld, field));
                code.Add(new CilInstruction(CilOpCodes.Ldloc, at));
                code.Add(new CilInstruction(CilOpCodes.Ldloc, word));
                code.Add(new CilInstruction(CilOpCodes.Stelem, kind));
                code.Add(passed);
                code.Add(new CilInstruction(CilOpCodes.Ldc_I4_1));
                code.Add(new CilInstruction(CilOpCodes.Add));
                code.Add(new CilInstruction(CilOpCodes.Stloc, at));
                code.Add(tests);
                code.Add(Bound(limits, field, held));
                code.Add(new CilInstruction(CilOpCodes.Blt, new CilInstructionLabel(reading)));

                continue;
            }

            if (locations is { } count)
            {
                var copying = new CilInstruction(CilOpCodes.Ldarg, into);
                var checks = new CilInstruction(CilOpCodes.Ldloc, at);
                var type = element.ToTypeDefOrRef();
                code.Add(new CilInstruction(CilOpCodes.Ldc_I4_0));
                code.Add(new CilInstruction(CilOpCodes.Stloc, at));
                code.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(checks)));
                code.Add(copying);
                code.Add(new CilInstruction(CilOpCodes.Ldfld, field));
                code.Add(new CilInstruction(CilOpCodes.Ldloc, at));
                code.Add(new CilInstruction(CilOpCodes.Ldarg, from));
                code.Add(new CilInstruction(CilOpCodes.Ldfld, field));
                code.Add(new CilInstruction(CilOpCodes.Ldloc, at));
                code.Add(new CilInstruction(CilOpCodes.Ldelem, type));
                code.Add(new CilInstruction(CilOpCodes.Stelem, type));
                code.Add(new CilInstruction(CilOpCodes.Ldloc, at));
                code.Add(new CilInstruction(CilOpCodes.Ldc_I4_1));
                code.Add(new CilInstruction(CilOpCodes.Add));
                code.Add(new CilInstruction(CilOpCodes.Stloc, at));
                code.Add(checks);
                code.Add(Bound(limits, field, count));
                code.Add(new CilInstruction(CilOpCodes.Blt, new CilInstructionLabel(copying)));

                continue;
            }

            code.Add(new CilInstruction(CilOpCodes.Ldarg, into));
            code.Add(new CilInstruction(CilOpCodes.Ldarg, from));
            code.Add(new CilInstruction(CilOpCodes.Ldfld, field));
            code.Add(new CilInstruction(CilOpCodes.Stfld, field));
        }

        code.Add(new CilInstruction(CilOpCodes.Ret));
    }

    private CilLocalVariable WriteLimit(
        CilMethodBody body, FieldDefinition reach, int length, Parameter from, Parameter into)
    {
        var code = body.Instructions;
        var word = reach.Signature!.FieldType;
        var wider = new CilLocalVariable(word);
        var other = new CilLocalVariable(word);
        var limit = new CilLocalVariable(_module.CorLibTypeFactory.Int32);
        body.LocalVariables.Add(wider);
        body.LocalVariables.Add(other);
        body.LocalVariables.Add(limit);

        var wide = new CilInstruction(CilOpCodes.Nop);
        var inside = new CilInstruction(CilOpCodes.Nop);
        code.Add(new CilInstruction(CilOpCodes.Ldarg, into));
        code.Add(new CilInstruction(CilOpCodes.Ldfld, reach));
        code.Add(new CilInstruction(CilOpCodes.Stloc, wider));
        code.Add(new CilInstruction(CilOpCodes.Ldarg, from));
        code.Add(new CilInstruction(CilOpCodes.Ldfld, reach));
        code.Add(new CilInstruction(CilOpCodes.Stloc, other));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, wider));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, other));
        code.Add(new CilInstruction(CilOpCodes.Bge_Un, new CilInstructionLabel(wide)));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, other));
        code.Add(new CilInstruction(CilOpCodes.Stloc, wider));
        code.Add(wide);
        code.Add(new CilInstruction(CilOpCodes.Ldloc, wider));
        code.Add(new CilInstruction(CilOpCodes.Ldc_I8, (long)length - 1));
        code.Add(new CilInstruction(CilOpCodes.Ble_Un, new CilInstructionLabel(inside)));
        code.Add(new CilInstruction(CilOpCodes.Ldc_I8, (long)length - 1));
        code.Add(new CilInstruction(CilOpCodes.Stloc, wider));
        code.Add(inside);
        code.Add(new CilInstruction(CilOpCodes.Ldloc, wider));
        code.Add(new CilInstruction(CilOpCodes.Conv_I4));
        code.Add(new CilInstruction(CilOpCodes.Ldc_I4_1));
        code.Add(new CilInstruction(CilOpCodes.Add));
        code.Add(new CilInstruction(CilOpCodes.Stloc, limit));

        return limit;
    }

    private static CilInstruction Bound(
        IReadOnlyDictionary<FieldDefinition, CilLocalVariable> limits, FieldDefinition field, int length)
    {
        return limits.TryGetValue(field, out var limit)
            ? new CilInstruction(CilOpCodes.Ldloc, limit)
            : new CilInstruction(CilOpCodes.Ldc_I4, length);
    }

    private void WritePages(
        CilMethodBody body,
        FieldDefinition field,
        TypeSignature element,
        int pages,
        Parameter from,
        Parameter into,
        bool fresh)
    {
        var corlib = _module.CorLibTypeFactory;
        var code = body.Instructions;
        var listed = _listings[field];
        var listing = new CilLocalVariable(corlib.Int32.MakeSzArrayType());
        var last = new CilLocalVariable(corlib.Int32);
        var index = new CilLocalVariable(corlib.Int32);
        var page = new CilLocalVariable(corlib.Int32);
        var at = new CilLocalVariable(corlib.Int32);
        var source = new CilLocalVariable(element.MakeSzArrayType());
        var target = new CilLocalVariable(element.MakeSzArrayType());
        var word = new CilLocalVariable(element);
        body.LocalVariables.Add(listing);
        body.LocalVariables.Add(last);
        body.LocalVariables.Add(index);
        body.LocalVariables.Add(page);
        body.LocalVariables.Add(at);
        body.LocalVariables.Add(source);
        body.LocalVariables.Add(target);
        body.LocalVariables.Add(word);

        var kind = element.ToTypeDefOrRef();
        var done = new CilInstruction(CilOpCodes.Nop);
        var pageLoop = new CilInstruction(CilOpCodes.Ldloc, listing);
        var pageNext = new CilInstruction(CilOpCodes.Ldloc, index);
        var pageTest = new CilInstruction(CilOpCodes.Ldloc, index);
        var laid = new CilInstruction(CilOpCodes.Ldarg, into);
        var copying = new CilInstruction(CilOpCodes.Ldc_I4_0);
        var wordLoop = new CilInstruction(CilOpCodes.Ldloc, source);
        var wordNext = new CilInstruction(CilOpCodes.Ldloc, at);
        var wordTest = new CilInstruction(CilOpCodes.Ldloc, at);

        code.Add(new CilInstruction(CilOpCodes.Ldarg, from));
        code.Add(new CilInstruction(CilOpCodes.Ldfld, listed));
        code.Add(new CilInstruction(CilOpCodes.Stloc, listing));
        code.Add(new CilInstruction(CilOpCodes.Ldarg, into));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, listing));
        code.Add(new CilInstruction(CilOpCodes.Stfld, listed));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, listing));
        code.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(done)));
        if (!fresh)
        {
            code.Add(new CilInstruction(CilOpCodes.Ldarg, into));
            code.Add(new CilInstruction(CilOpCodes.Ldc_I4, pages));
            code.Add(new CilInstruction(CilOpCodes.Newarr, element.MakeSzArrayType().ToTypeDefOrRef()));
            code.Add(new CilInstruction(CilOpCodes.Stfld, field));
        }

        code.Add(new CilInstruction(CilOpCodes.Ldloc, listing));
        code.Add(new CilInstruction(CilOpCodes.Ldc_I4_0));
        code.Add(new CilInstruction(CilOpCodes.Ldelem_I4));
        code.Add(new CilInstruction(CilOpCodes.Stloc, last));
        code.Add(new CilInstruction(CilOpCodes.Ldc_I4_1));
        code.Add(new CilInstruction(CilOpCodes.Stloc, index));
        code.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(pageTest)));

        code.Add(pageLoop);
        code.Add(new CilInstruction(CilOpCodes.Ldloc, index));
        code.Add(new CilInstruction(CilOpCodes.Ldelem_I4));
        code.Add(new CilInstruction(CilOpCodes.Stloc, page));
        code.Add(new CilInstruction(CilOpCodes.Ldarg, from));
        code.Add(new CilInstruction(CilOpCodes.Ldfld, field));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, page));
        code.Add(new CilInstruction(CilOpCodes.Ldelem_Ref));
        code.Add(new CilInstruction(CilOpCodes.Stloc, source));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, source));
        code.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(pageNext)));
        code.Add(new CilInstruction(CilOpCodes.Ldarg, into));
        code.Add(new CilInstruction(CilOpCodes.Ldfld, field));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, page));
        code.Add(new CilInstruction(CilOpCodes.Ldelem_Ref));
        code.Add(new CilInstruction(CilOpCodes.Stloc, target));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, target));
        code.Add(new CilInstruction(CilOpCodes.Brtrue, new CilInstructionLabel(copying)));
        code.Add(new CilInstruction(CilOpCodes.Ldc_I4, PageSize));
        code.Add(new CilInstruction(CilOpCodes.Newarr, kind));
        code.Add(new CilInstruction(CilOpCodes.Stloc, target));
        code.Add(laid);
        code.Add(new CilInstruction(CilOpCodes.Ldfld, field));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, page));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, target));
        code.Add(new CilInstruction(CilOpCodes.Stelem_Ref));

        code.Add(copying);
        code.Add(new CilInstruction(CilOpCodes.Stloc, at));
        code.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(wordTest)));
        code.Add(wordLoop);
        code.Add(new CilInstruction(CilOpCodes.Ldloc, at));
        code.Add(new CilInstruction(CilOpCodes.Ldelem, kind));
        code.Add(new CilInstruction(CilOpCodes.Stloc, word));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, word));
        code.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(wordNext)));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, target));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, at));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, word));
        code.Add(new CilInstruction(CilOpCodes.Stelem, kind));
        code.Add(wordNext);
        code.Add(new CilInstruction(CilOpCodes.Ldc_I4_1));
        code.Add(new CilInstruction(CilOpCodes.Add));
        code.Add(new CilInstruction(CilOpCodes.Stloc, at));
        code.Add(wordTest);
        code.Add(new CilInstruction(CilOpCodes.Ldc_I4, PageSize));
        code.Add(new CilInstruction(CilOpCodes.Blt, new CilInstructionLabel(wordLoop)));

        code.Add(pageNext);
        code.Add(new CilInstruction(CilOpCodes.Ldc_I4_1));
        code.Add(new CilInstruction(CilOpCodes.Add));
        code.Add(new CilInstruction(CilOpCodes.Stloc, index));
        code.Add(pageTest);
        code.Add(new CilInstruction(CilOpCodes.Ldloc, last));
        code.Add(new CilInstruction(CilOpCodes.Ble, new CilInstructionLabel(pageLoop)));
        code.Add(done);
    }

    private void ListPages(CilMethodBody body, FieldDefinition field, int pages, CilLocalVariable block)
    {
        var corlib = _module.CorLibTypeFactory;
        var code = body.Instructions;
        var listing = new CilLocalVariable(corlib.Int32.MakeSzArrayType());
        var last = new CilLocalVariable(corlib.Int32);
        var page = new CilLocalVariable(corlib.Int32);
        body.LocalVariables.Add(listing);
        body.LocalVariables.Add(last);
        body.LocalVariables.Add(page);

        var next = new CilInstruction(CilOpCodes.Ldloc, page);
        var test = new CilInstruction(CilOpCodes.Ldloc, page);
        var loop = new CilInstruction(CilOpCodes.Ldloc, block);

        code.Add(new CilInstruction(CilOpCodes.Ldc_I4, pages + 1));
        code.Add(new CilInstruction(CilOpCodes.Newarr, corlib.Int32.ToTypeDefOrRef()));
        code.Add(new CilInstruction(CilOpCodes.Stloc, listing));
        code.Add(new CilInstruction(CilOpCodes.Ldc_I4_0));
        code.Add(new CilInstruction(CilOpCodes.Stloc, last));
        code.Add(new CilInstruction(CilOpCodes.Ldc_I4_0));
        code.Add(new CilInstruction(CilOpCodes.Stloc, page));
        code.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(test)));

        code.Add(loop);
        code.Add(new CilInstruction(CilOpCodes.Ldfld, field));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, page));
        code.Add(new CilInstruction(CilOpCodes.Ldelem_Ref));
        code.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(next)));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, last));
        code.Add(new CilInstruction(CilOpCodes.Ldc_I4_1));
        code.Add(new CilInstruction(CilOpCodes.Add));
        code.Add(new CilInstruction(CilOpCodes.Stloc, last));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, listing));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, last));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, page));
        code.Add(new CilInstruction(CilOpCodes.Stelem_I4));
        code.Add(next);
        code.Add(new CilInstruction(CilOpCodes.Ldc_I4_1));
        code.Add(new CilInstruction(CilOpCodes.Add));
        code.Add(new CilInstruction(CilOpCodes.Stloc, page));
        code.Add(test);
        code.Add(new CilInstruction(CilOpCodes.Ldc_I4, pages));
        code.Add(new CilInstruction(CilOpCodes.Blt, new CilInstructionLabel(loop)));

        code.Add(new CilInstruction(CilOpCodes.Ldloc, listing));
        code.Add(new CilInstruction(CilOpCodes.Ldc_I4_0));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, last));
        code.Add(new CilInstruction(CilOpCodes.Stelem_I4));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, block));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, listing));
        code.Add(new CilInstruction(CilOpCodes.Stfld, _listings[field]));
    }

    private void WriteCreate()
    {
        var body = _makes.CilMethodBody!;
        var made = new CilLocalVariable(Block);
        var opened = new CilLocalVariable(Block);
        body.LocalVariables.Add(made);
        body.LocalVariables.Add(opened);

        var code = body.Instructions;
        var loadResult = new CilInstruction(CilOpCodes.Ldloc, made);
        code.Add(new CilInstruction(CilOpCodes.Newobj, _made));
        code.Add(new CilInstruction(CilOpCodes.Stloc, made));
        code.Add(new CilInstruction(CilOpCodes.Volatile));
        code.Add(new CilInstruction(CilOpCodes.Ldsfld, _template));
        code.Add(new CilInstruction(CilOpCodes.Stloc, opened));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, opened));
        code.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(loadResult)));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, opened));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, made));
        code.Add(new CilInstruction(CilOpCodes.Call, _fills));
        code.Add(loadResult);
        code.Add(new CilInstruction(CilOpCodes.Ret));
    }

    private void WriteReset()
    {
        var body = _resets!.CilMethodBody!;
        var opened = new CilLocalVariable(Block);
        body.LocalVariables.Add(opened);

        var code = body.Instructions;
        var done = new CilInstruction(CilOpCodes.Ret);
        code.Add(new CilInstruction(CilOpCodes.Volatile));
        code.Add(new CilInstruction(CilOpCodes.Ldsfld, _template));
        code.Add(new CilInstruction(CilOpCodes.Stloc, opened));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, opened));
        code.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(done)));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, opened));
        code.Add(new CilInstruction(CilOpCodes.Ldarg, _resets.Parameters[0]));
        code.Add(new CilInstruction(CilOpCodes.Call, _copies));
        code.Add(done);
    }

    private void WriteTop()
    {
        var corlib = _module.CorLibTypeFactory;
        var identifies = _module.DefaultImporter.ImportMethod(
            typeof(Environment).GetProperty(nameof(Environment.CurrentManagedThreadId))?.GetMethod
            ?? throw new EmissionException("The host has no identifier of the running thread."));

        var reads = _gets.CilMethodBody!;
        var at = new CilLocalVariable(corlib.Int32);
        var run = new CilLocalVariable(Block.MakeSzArrayType());
        reads.LocalVariables.Add(at);
        reads.LocalVariables.Add(run);
        var code = reads.Instructions;
        var none = new CilInstruction(CilOpCodes.Ldnull);
        code.Add(new CilInstruction(CilOpCodes.Call, identifies));
        code.Add(new CilInstruction(CilOpCodes.Stloc, at));
        code.Add(new CilInstruction(CilOpCodes.Ldsfld, _tops));
        code.Add(new CilInstruction(CilOpCodes.Stloc, run));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, run));
        code.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(none)));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, at));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, run));
        code.Add(new CilInstruction(CilOpCodes.Ldlen));
        code.Add(new CilInstruction(CilOpCodes.Conv_I4));
        code.Add(new CilInstruction(CilOpCodes.Bge, new CilInstructionLabel(none)));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, run));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, at));
        code.Add(new CilInstruction(CilOpCodes.Ldelem_Ref));
        code.Add(new CilInstruction(CilOpCodes.Ret));
        code.Add(none);
        code.Add(new CilInstruction(CilOpCodes.Ret));

        var writes = _sets.CilMethodBody!;
        var position = new CilLocalVariable(corlib.Int32);
        var held = new CilLocalVariable(Block.MakeSzArrayType());
        var widened = new CilLocalVariable(Block.MakeSzArrayType());
        var copied = new CilLocalVariable(corlib.Int32);
        writes.LocalVariables.Add(position);
        writes.LocalVariables.Add(held);
        writes.LocalVariables.Add(widened);
        writes.LocalVariables.Add(copied);
        code = writes.Instructions;
        var widens = new CilInstruction(CilOpCodes.Ldloc, position);
        var installs = new CilInstruction(CilOpCodes.Ldloc, widened);
        var checks = new CilInstruction(CilOpCodes.Ldloc, copied);
        var copying = new CilInstruction(CilOpCodes.Ldloc, widened);
        var fits = new CilInstruction(CilOpCodes.Ldloc, held);
        var puts = new CilInstruction(CilOpCodes.Ldloc, widened);
        code.Add(new CilInstruction(CilOpCodes.Call, identifies));
        code.Add(new CilInstruction(CilOpCodes.Stloc, position));
        code.Add(new CilInstruction(CilOpCodes.Call, _topping.Enters));
        code.Add(new CilInstruction(CilOpCodes.Ldsfld, _tops));
        code.Add(new CilInstruction(CilOpCodes.Stloc, held));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, held));
        code.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(widens)));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, position));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, held));
        code.Add(new CilInstruction(CilOpCodes.Ldlen));
        code.Add(new CilInstruction(CilOpCodes.Conv_I4));
        code.Add(new CilInstruction(CilOpCodes.Blt, new CilInstructionLabel(fits)));

        code.Add(widens);
        code.Add(new CilInstruction(CilOpCodes.Ldc_I4_2));
        code.Add(new CilInstruction(CilOpCodes.Mul));
        code.Add(new CilInstruction(CilOpCodes.Ldc_I4, 16));
        code.Add(new CilInstruction(CilOpCodes.Add));
        code.Add(new CilInstruction(CilOpCodes.Newarr, _type));
        code.Add(new CilInstruction(CilOpCodes.Stloc, widened));
        code.Add(new CilInstruction(CilOpCodes.Ldc_I4_0));
        code.Add(new CilInstruction(CilOpCodes.Stloc, copied));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, held));
        code.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(installs)));
        code.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(checks)));
        code.Add(copying);
        code.Add(new CilInstruction(CilOpCodes.Ldloc, copied));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, held));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, copied));
        code.Add(new CilInstruction(CilOpCodes.Ldelem_Ref));
        code.Add(new CilInstruction(CilOpCodes.Stelem_Ref));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, copied));
        code.Add(new CilInstruction(CilOpCodes.Ldc_I4_1));
        code.Add(new CilInstruction(CilOpCodes.Add));
        code.Add(new CilInstruction(CilOpCodes.Stloc, copied));
        code.Add(checks);
        code.Add(new CilInstruction(CilOpCodes.Ldloc, held));
        code.Add(new CilInstruction(CilOpCodes.Ldlen));
        code.Add(new CilInstruction(CilOpCodes.Conv_I4));
        code.Add(new CilInstruction(CilOpCodes.Blt, new CilInstructionLabel(copying)));
        code.Add(installs);
        code.Add(new CilInstruction(CilOpCodes.Stsfld, _tops));
        code.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(puts)));
        code.Add(fits);
        code.Add(new CilInstruction(CilOpCodes.Stloc, widened));
        code.Add(puts);
        code.Add(new CilInstruction(CilOpCodes.Ldloc, position));
        code.Add(new CilInstruction(CilOpCodes.Ldarg_0));
        code.Add(new CilInstruction(CilOpCodes.Stelem_Ref));
        code.Add(new CilInstruction(CilOpCodes.Call, _topping.Exits));
        code.Add(new CilInstruction(CilOpCodes.Ret));
    }

    private void WriteCurrent()
    {
        var body = _current.CilMethodBody!;
        var code = body.Instructions;
        if (_inUse is null)
        {
            code.Add(new CilInstruction(CilOpCodes.Call, _gets));
            code.Add(new CilInstruction(CilOpCodes.Ret));

            return;
        }

        var top = new CilLocalVariable(Block);
        body.LocalVariables.Add(top);
        var none = new CilInstruction(CilOpCodes.Ldnull);
        code.Add(new CilInstruction(CilOpCodes.Call, _gets));
        code.Add(new CilInstruction(CilOpCodes.Stloc, top));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, top));
        code.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(none)));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, top));
        code.Add(new CilInstruction(CilOpCodes.Ldfld, _inUse));
        code.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(none)));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, top));
        code.Add(new CilInstruction(CilOpCodes.Ret));
        code.Add(none);
        code.Add(new CilInstruction(CilOpCodes.Ret));
    }

    private void WriteClaim()
    {
        var body = _claims.CilMethodBody!;
        var code = body.Instructions;
        var claimed = new CilLocalVariable(Block);
        body.LocalVariables.Add(claimed);

        // An entry made from inside a block's call out parks that block until the entry returns its own.
        if (_parks is not null) code.Add(new CilInstruction(CilOpCodes.Call, _parks));

        if (_claim is BlockClaim.Pooled)
        {
            WritePooledClaim(body, claimed);
        }
        else if (_claim is BlockClaim.Fresh)
        {
            var outer = new CilLocalVariable(Block);
            body.LocalVariables.Add(outer);
            code.Add(new CilInstruction(CilOpCodes.Call, _gets));
            code.Add(new CilInstruction(CilOpCodes.Stloc, outer));
            code.Add(new CilInstruction(CilOpCodes.Call, _makes));
            code.Add(new CilInstruction(CilOpCodes.Stloc, claimed));
            code.Add(new CilInstruction(CilOpCodes.Ldloc, claimed));
            code.Add(new CilInstruction(CilOpCodes.Ldloc, outer));
            code.Add(new CilInstruction(CilOpCodes.Stfld, _shallower));
            code.Add(new CilInstruction(CilOpCodes.Ldloc, claimed));
            code.Add(new CilInstruction(CilOpCodes.Call, _sets));
        }
        else
        {
            var takes = new CilInstruction(CilOpCodes.Ldloc, claimed);
            var deeper = new CilLocalVariable(Block);
            body.LocalVariables.Add(deeper);
            var held = new CilInstruction(CilOpCodes.Ldloc, claimed);
            var made = new CilInstruction(CilOpCodes.Ldloc, deeper);

            code.Add(new CilInstruction(CilOpCodes.Call, _gets));
            code.Add(new CilInstruction(CilOpCodes.Stloc, claimed));
            code.Add(new CilInstruction(CilOpCodes.Ldloc, claimed));
            code.Add(new CilInstruction(CilOpCodes.Brtrue, new CilInstructionLabel(held)));
            code.Add(new CilInstruction(CilOpCodes.Call, _makes));
            code.Add(new CilInstruction(CilOpCodes.Stloc, claimed));
            code.Add(new CilInstruction(CilOpCodes.Ldloc, claimed));
            code.Add(new CilInstruction(CilOpCodes.Call, _sets));
            code.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(takes)));

            code.Add(held);
            code.Add(new CilInstruction(CilOpCodes.Ldfld, _inUse!));
            code.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(takes)));
            code.Add(new CilInstruction(CilOpCodes.Ldloc, claimed));
            code.Add(new CilInstruction(CilOpCodes.Ldfld, _deeper!));
            code.Add(new CilInstruction(CilOpCodes.Stloc, deeper));
            code.Add(new CilInstruction(CilOpCodes.Ldloc, deeper));
            code.Add(new CilInstruction(CilOpCodes.Brtrue, new CilInstructionLabel(made)));
            code.Add(new CilInstruction(CilOpCodes.Call, _makes));
            code.Add(new CilInstruction(CilOpCodes.Stloc, deeper));
            code.Add(new CilInstruction(CilOpCodes.Ldloc, deeper));
            code.Add(new CilInstruction(CilOpCodes.Ldloc, claimed));
            code.Add(new CilInstruction(CilOpCodes.Stfld, _shallower));
            code.Add(new CilInstruction(CilOpCodes.Ldloc, claimed));
            code.Add(new CilInstruction(CilOpCodes.Ldloc, deeper));
            code.Add(new CilInstruction(CilOpCodes.Stfld, _deeper!));

            code.Add(made);
            code.Add(new CilInstruction(CilOpCodes.Stloc, claimed));
            code.Add(new CilInstruction(CilOpCodes.Ldloc, claimed));
            code.Add(new CilInstruction(CilOpCodes.Call, _sets));

            code.Add(takes);
            code.Add(new CilInstruction(CilOpCodes.Ldc_I4_1));
            code.Add(new CilInstruction(CilOpCodes.Stfld, _inUse!));
        }

        if (_heap is not null)
        {
            code.Add(new CilInstruction(CilOpCodes.Ldloc, claimed));
            code.Add(new CilInstruction(CilOpCodes.Ldsfld, _heap.Holder));
            code.Add(new CilInstruction(CilOpCodes.Ldloc, claimed));
            code.Add(new CilInstruction(CilOpCodes.Callvirt, _heap.Cloned.Claims));
            code.Add(new CilInstruction(CilOpCodes.Stfld, _standing!));
        }

        code.Add(new CilInstruction(CilOpCodes.Ldloc, claimed));
        code.Add(new CilInstruction(CilOpCodes.Ret));
    }

    private void WritePooledClaim(CilMethodBody body, CilLocalVariable claimed)
    {
        var code = body.Instructions;
        var outer = new CilLocalVariable(Block);
        body.LocalVariables.Add(outer);
        code.Add(new CilInstruction(CilOpCodes.Call, _gets));
        code.Add(new CilInstruction(CilOpCodes.Stloc, outer));

        var empty = new CilInstruction(CilOpCodes.Nop);
        Pooling(code,
        [
            new CilInstruction(CilOpCodes.Ldsfld, _pool!),
            new CilInstruction(CilOpCodes.Stloc, claimed),
            new CilInstruction(CilOpCodes.Ldloc, claimed),
            new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(empty)),
            new CilInstruction(CilOpCodes.Ldloc, claimed),
            new CilInstruction(CilOpCodes.Ldfld, _nextFree!),
            new CilInstruction(CilOpCodes.Stsfld, _pool!),
            empty
        ]);

        var laid = new CilInstruction(CilOpCodes.Ldloc, claimed);
        var reused = new CilInstruction(CilOpCodes.Ldloc, claimed);
        code.Add(new CilInstruction(CilOpCodes.Ldloc, claimed));
        code.Add(new CilInstruction(CilOpCodes.Brtrue, new CilInstructionLabel(reused)));
        code.Add(new CilInstruction(CilOpCodes.Call, _makes));
        code.Add(new CilInstruction(CilOpCodes.Stloc, claimed));
        code.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(laid)));
        code.Add(reused);
        code.Add(new CilInstruction(CilOpCodes.Call, _resets!));
        code.Add(laid);
        code.Add(new CilInstruction(CilOpCodes.Ldloc, outer));
        code.Add(new CilInstruction(CilOpCodes.Stfld, _shallower));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, claimed));
        code.Add(new CilInstruction(CilOpCodes.Call, _sets));
    }

    private IReadOnlyList<CilInstruction> PutBack(Parameter given)
    {
        return
        [
            new CilInstruction(CilOpCodes.Ldarg, given),
            new CilInstruction(CilOpCodes.Ldsfld, _pool!),
            new CilInstruction(CilOpCodes.Stfld, _nextFree!),
            new CilInstruction(CilOpCodes.Ldarg, given),
            new CilInstruction(CilOpCodes.Stsfld, _pool!)
        ];
    }

    private void Pooling(CilInstructionCollection code, IReadOnlyList<CilInstruction> held)
    {
        code.Add(new CilInstruction(CilOpCodes.Call, _pooling!.Enters));
        foreach (var instruction in held) code.Add(instruction);
        code.Add(new CilInstruction(CilOpCodes.Call, _pooling.Exits));
    }

    // A negative result is an engine object of the handle store and is kept for the heap's life.
    private void WriteKeepResult()
    {
        var code = _keepsResult.CilMethodBody!.Instructions;
        var done = new CilInstruction(CilOpCodes.Ret);
        if (_heap is not null)
        {
            code.Add(new CilInstruction(CilOpCodes.Ldarg_0));
            code.Add(new CilInstruction(CilOpCodes.Ldc_I4_0));
            code.Add(new CilInstruction(CilOpCodes.Conv_I8));
            code.Add(new CilInstruction(CilOpCodes.Bge, new CilInstructionLabel(done)));
            code.Add(new CilInstruction(CilOpCodes.Ldsfld, _heap.Holder));
            code.Add(new CilInstruction(CilOpCodes.Ldarg_0));
            code.Add(new CilInstruction(CilOpCodes.Neg));
            code.Add(new CilInstruction(CilOpCodes.Callvirt, _heap.Cloned.Retain));
        }

        code.Add(done);
    }

    private void WriteRelease()
    {
        var body = _releases.CilMethodBody!;
        var code = body.Instructions;
        var given = _releases.Parameters[0];

        if (_heap is not null)
        {
            code.Add(new CilInstruction(CilOpCodes.Ldsfld, _heap.Holder));
            code.Add(new CilInstruction(CilOpCodes.Ldarg, given));
            code.Add(new CilInstruction(CilOpCodes.Ldfld, _standing!));
            code.Add(new CilInstruction(CilOpCodes.Callvirt, _heap.Cloned.Releases));
            code.Add(new CilInstruction(CilOpCodes.Ldarg, given));
            code.Add(new CilInstruction(CilOpCodes.Ldnull));
            code.Add(new CilInstruction(CilOpCodes.Stfld, _standing!));
        }

        var kept = new CilInstruction(CilOpCodes.Nop);
        code.Add(new CilInstruction(CilOpCodes.Volatile));
        code.Add(new CilInstruction(CilOpCodes.Ldsfld, _opener));
        code.Add(new CilInstruction(CilOpCodes.Ldarg, given));
        code.Add(new CilInstruction(CilOpCodes.Bne_Un, new CilInstructionLabel(kept)));
        code.Add(new CilInstruction(CilOpCodes.Ldnull));
        code.Add(new CilInstruction(CilOpCodes.Volatile));
        code.Add(new CilInstruction(CilOpCodes.Stsfld, _opener));
        code.Add(kept);

        if (_inUse is null)
        {
            code.Add(new CilInstruction(CilOpCodes.Ldarg, given));
            code.Add(new CilInstruction(CilOpCodes.Ldfld, _shallower));
            code.Add(new CilInstruction(CilOpCodes.Call, _sets));
            if (_pool is not null) Pooling(code, PutBack(given));
            code.Add(new CilInstruction(CilOpCodes.Ret));

            return;
        }

        var shallower = new CilLocalVariable(Block);
        body.LocalVariables.Add(shallower);
        var done = new CilInstruction(CilOpCodes.Ret);
        code.Add(new CilInstruction(CilOpCodes.Ldarg, given));
        code.Add(new CilInstruction(CilOpCodes.Ldc_I4_0));
        code.Add(new CilInstruction(CilOpCodes.Stfld, _inUse));
        code.Add(new CilInstruction(CilOpCodes.Ldarg, given));
        code.Add(new CilInstruction(CilOpCodes.Ldfld, _shallower));
        code.Add(new CilInstruction(CilOpCodes.Stloc, shallower));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, shallower));
        code.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(done)));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, shallower));
        code.Add(new CilInstruction(CilOpCodes.Call, _sets));
        code.Add(done);
    }

    private void WriteOpening(MethodDefinition opened)
    {
        var body = new CilMethodBody { InitializeLocals = true };
        opened.CilMethodBody = body;
        var held = new CilLocalVariable(Block);
        var copied = new CilLocalVariable(Block);
        body.LocalVariables.Add(held);
        body.LocalVariables.Add(copied);

        var code = body.Instructions;
        var done = new CilInstruction(CilOpCodes.Ret);
        var copies = new CilInstruction(CilOpCodes.Newobj, _made);

        code.Add(new CilInstruction(CilOpCodes.Call, _current));
        code.Add(new CilInstruction(CilOpCodes.Stloc, held));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, held));
        code.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(done)));
        code.Add(new CilInstruction(CilOpCodes.Volatile));
        code.Add(new CilInstruction(CilOpCodes.Ldsfld, _template));
        code.Add(new CilInstruction(CilOpCodes.Brtrue, new CilInstructionLabel(done)));
        foreach (var (field, _, locations) in _declaredFields)
            if (locations is { } count && _paged.Contains(field))
                ListPages(body, field, (count + PageSize - 1) / PageSize, held);

        code.Add(copies);
        code.Add(new CilInstruction(CilOpCodes.Stloc, copied));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, held));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, copied));
        code.Add(new CilInstruction(CilOpCodes.Call, _fills));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, held));
        code.Add(new CilInstruction(CilOpCodes.Volatile));
        code.Add(new CilInstruction(CilOpCodes.Stsfld, _opener));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, copied));
        code.Add(new CilInstruction(CilOpCodes.Volatile));
        code.Add(new CilInstruction(CilOpCodes.Stsfld, _template));
        code.Add(done);
    }

    private void WriteBlockState(ClonedHeap cloned)
    {
        var body = _standingNow!.CilMethodBody!;
        var held = new CilLocalVariable(Block);
        body.LocalVariables.Add(held);
        var code = body.Instructions;
        var none = new CilInstruction(CilOpCodes.Ldnull);
        code.Add(new CilInstruction(CilOpCodes.Call, _current));
        code.Add(new CilInstruction(CilOpCodes.Stloc, held));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, held));
        code.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(none)));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, held));
        code.Add(new CilInstruction(CilOpCodes.Ldfld, _standing!));
        code.Add(new CilInstruction(CilOpCodes.Ret));
        code.Add(none);
        code.Add(new CilInstruction(CilOpCodes.Ret));

        WriteStateCall(_parks!, cloned.StateSignature, cloned.Parks);
        WriteStateCall(_unparks!, cloned.StateSignature, cloned.Unparks);
    }

    private void WriteStateCall(MethodDefinition member, TypeSignature current, MethodDefinition called)
    {
        var body = member.CilMethodBody!;
        var held = new CilLocalVariable(current);
        body.LocalVariables.Add(held);
        var code = body.Instructions;
        var done = new CilInstruction(CilOpCodes.Ret);
        code.Add(new CilInstruction(CilOpCodes.Call, _standingNow!));
        code.Add(new CilInstruction(CilOpCodes.Stloc, held));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, held));
        code.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(done)));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, held));
        code.Add(new CilInstruction(CilOpCodes.Callvirt, called));
        code.Add(done);
    }
}
