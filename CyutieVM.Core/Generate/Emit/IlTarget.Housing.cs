using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Generate.Emit;

// Once every body is written, the chosen locations move from the holder's static fields into one object. Members that
// reach them take the object as their last parameter. Each host entry becomes a member that creates the object and runs
// the routine.
internal sealed partial class IlTarget
{
    private const ulong HousingDomain = 0x48_4F_55_53_45_4F_42_4AUL;

    private readonly Dictionary<MethodDefinition, MethodDefinition> _housedEntries = new();

    private readonly Dictionary<ApiState, FieldDefinition> _homed = new();

    /// <summary>
    /// Gets the type of the object the state was housed in. <c>null</c> means the state stayed in statics.
    /// </summary>
    public TypeSignature? HousingType { get; private set; }

    /// <summary>
    /// Moves the locations of the chosen home out of the holder into an object if the engine allows it.
    /// </summary>
    public StateHousing House(
        StateHome home, ulong order, bool enteredOnce, IReadOnlyCollection<ApiMethod> entries)
    {
        if (_body is not null) throw new EmissionException($"{_body.Routine} is open and not every body is written.");
        if (_housedEntries.Count > 0) throw new EmissionException("This target's state is housed already.");

        if (home is StateHome.Statics) return StateHousing.Static(home, null, StaticCount());
        if (Refused(enteredOnce, entries) is { } reason) return StateHousing.Static(home, reason, StaticCount());
        if (Reaching() is not { } called)
            return StateHousing.Static(home, "a member is reached other than by a call", StaticCount());

        if (Unreached(called) is { } outside) return StateHousing.Static(home, outside, StaticCount());

        var moving = Moving(home, order);
        if (moving.Count == 0) return StateHousing.Static(home, "no location is reached by sites alone", StaticCount());

        var corlib = _module.CorLibTypeFactory;
        var type = Declaring(corlib.Object.ToTypeDefOrRef());
        var self = type.ToTypeSignature();
        HousingType = self;
        var homed = new Dictionary<ApiState, FieldDefinition>();
        foreach (var state in moving)
        {
            var field = new FieldDefinition(CreateName(), FieldAttributes.Assembly, _fields[state].Signature!.FieldType);
            type.Fields.Add(field);
            homed[state] = field;
            _homed[state] = field;
        }

        var made = CreateMethod(type, moving, homed);

        var originals = new Dictionary<MethodDefinition, IReadOnlyList<TypeSignature>>();
        foreach (var entry in entries)
        {
            var routine = Realises(entry);
            originals[routine] = [.. routine.Signature!.ParameterTypes];
        }

        foreach (var method in called)
        {
            method.Signature!.ParameterTypes.Add(self);
            method.Parameters.PullUpdatesFromMethodSignature();
        }

        var members = new Dictionary<MethodDefinition, CilLocalVariable>();
        var inserted = new Dictionary<MethodDefinition, Dictionary<CilInstruction, List<CilInstruction>>>();
        foreach (var site in _sites)
            if (homed.TryGetValue(site.State, out var field))
                Reached(site, field, members, inserted);

        foreach (var method in called) MoveBlock(method, called, members, inserted);
        foreach (var (method, after) in inserted) Inserted(method, after);

        foreach (var (routine, parameters) in originals) _housedEntries[routine] = Entering(routine, parameters, made, self);

        foreach (var state in moving) Holder.Fields.Remove(_fields[state]);

        return new StateHousing(home, home, null, moving.Count, StaticCount());
    }

    private string? Refused(bool enteredOnce, IReadOnlyCollection<ApiMethod> entries)
    {
        if (!enteredOnce) return "the host may enter the engine other than once through the program's entry point";
        if (_isolation is not null) return "the entries run at once and each keeps its own block";
        if (_faces.Count > 0) return "the host resumes activations through types of the engine's own";

        return entries.Count == 0 ? "the host enters no program" : null;
    }

    private HashSet<MethodDefinition>? Reaching()
    {
        HashSet<MethodDefinition> called = [.. _routines.Values];
        foreach (var site in _sites)
        {
            if (!site.Method.IsStatic) return null;

            called.Add(site.Method);
        }

        var methods = Declared.SelectMany(type => type.Methods).Where(method => method.CilMethodBody is not null).ToList();

        bool grew;
        do
        {
            grew = false;
            foreach (var method in methods)
            {
                if (called.Contains(method) || !Calls(method, called)) continue;
                if (!method.IsStatic) return null;

                called.Add(method);
                grew = true;
            }
        } while (grew);

        foreach (var method in called)
        foreach (var instruction in method.CilMethodBody!.Instructions)
            if (instruction.Operand is MethodDefinition callee && called.Contains(callee)
                                                               && instruction.OpCode.Code is not CilCode.Call)
                return null;

        return called;
    }

    private string? Unreached(HashSet<MethodDefinition> called)
    {
        if (_handles is { } handles)
        {
            HashSet<MethodDefinition?> reached = [handles.Interns, handles.Resolves, handles.Binds, handles.Retains];
            if (reached.Any(method => method is not null && called.Contains(method)))
                return "the table of things the host holds reaches into the engine";
        }

        foreach (var type in _module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (called.Contains(method) || method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
                if (instruction.Operand is MethodDefinition callee && called.Contains(callee))
                    return $"a member outside the engine's routines reaches '{callee.Name}'";
        }

        return null;
    }

    private List<ApiState> Moving(StateHome home, ulong order)
    {
        HashSet<CilInstruction> sited = new(ReferenceEqualityComparer.Instance);
        foreach (var site in _sites)
        foreach (var instruction in site.Written)
            sited.Add(instruction);

        List<ApiState> candidates = [];
        foreach (var state in _holds)
            if (!_laidOnce.Contains(state) && !_exchanged.Contains(state) && !_claimedRuns.Contains(state))
                candidates.Add(state);

        if (_runImage is not null) candidates.Add(_runImage);

        Dictionary<FieldDefinition, ApiState> byField = new(ReferenceEqualityComparer.Instance);
        foreach (var candidate in candidates) byField[_fields[candidate]] = candidate;

        var own = Holder.GetStaticConstructor();
        foreach (var method in _module.GetAllTypes().SelectMany(type => type.Methods))
        {
            if (method.CilMethodBody is not { } body || ReferenceEquals(method, own))
                continue;

            foreach (var instruction in body.Instructions)
                if (instruction.Operand is FieldDefinition field && !sited.Contains(instruction)
                                                                   && byField.Remove(field, out var read))
                    candidates.Remove(read);
        }

        var words = new WordStream(order, HousingDomain);
        if (home is StateHome.Split && candidates.Count > 1)
        {
            var kept = candidates.Where(_ => (words.Next() & 1) == 0).ToList();
            if (kept.Count == 0) kept.Add(candidates[0]);
            if (kept.Count == candidates.Count) kept.RemoveAt(kept.Count - 1);

            candidates = kept;
        }

        for (var at = candidates.Count - 1; at > 0; at--)
        {
            var with = (int)(words.Next() % (ulong)(at + 1));
            (candidates[at], candidates[with]) = (candidates[with], candidates[at]);
        }

        return candidates;
    }

    private MethodDefinition CreateMethod(TypeDefinition type, List<ApiState> moving, Dictionary<ApiState, FieldDefinition> homed)
    {
        var corlib = _module.CorLibTypeFactory;
        var made = MethodDefinition.CreateConstructor(_module, []);
        made.Attributes = MethodAttributes.Assembly | MethodAttributes.HideBySig | MethodAttributes.SpecialName
                          | MethodAttributes.RuntimeSpecialName;

        type.Methods.Add(made);
        made.CilMethodBody = new CilMethodBody();

        var code = made.CilMethodBody.Instructions;
        code.Add(new CilInstruction(CilOpCodes.Ldarg_0));
        code.Add(new CilInstruction(
            CilOpCodes.Call,
            new MemberReference(
                corlib.Object.ToTypeDefOrRef(), Constructor, MethodSignature.CreateInstance(corlib.Void))));

        var initialiser = Holder.GetStaticConstructor()?.CilMethodBody?.Instructions;
        foreach (var state in moving)
        {
            if (initialiser is null) break;

            var statics = _fields[state];
            var at = -1;
            for (var look = 0; look < initialiser.Count && at < 0; look++)
                if (initialiser[look].OpCode.Code is CilCode.Stsfld && initialiser[look].Operand == statics)
                    at = look;

            if (at < 0) continue;

            var start = at;
            while (start > 0 && initialiser[start - 1].OpCode.Code is not CilCode.Stsfld) start--;

            code.Add(new CilInstruction(CilOpCodes.Ldarg_0));
            for (var copy = start; copy < at; copy++)
                code.Add(new CilInstruction(initialiser[copy].OpCode, initialiser[copy].Operand));

            code.Add(new CilInstruction(CilOpCodes.Stfld, homed[state]));
            for (var gone = at; gone >= start; gone--) initialiser.RemoveAt(gone);
        }

        code.Add(new CilInstruction(CilOpCodes.Ret));

        return made;
    }

    private MethodDefinition Entering(
        MethodDefinition routine, IReadOnlyList<TypeSignature> parameters, MethodDefinition made, TypeSignature self)
    {
        var entering = new MethodDefinition(
            CreateName(), EngineAccess.Member, MethodSignature.CreateStatic(routine.Signature!.ReturnType, [.. parameters]));

        Holder.Methods.Add(entering);
        entering.Parameters.PullUpdatesFromMethodSignature();

        var body = new CilMethodBody { InitializeLocals = true };
        entering.CilMethodBody = body;
        var housed = new CilLocalVariable(self);
        body.LocalVariables.Add(housed);

        var code = body.Instructions;
        code.Add(new CilInstruction(CilOpCodes.Newobj, made));
        code.Add(new CilInstruction(CilOpCodes.Stloc, housed));
        foreach (var parameter in entering.Parameters) code.Add(new CilInstruction(CilOpCodes.Ldarg, parameter));

        code.Add(new CilInstruction(CilOpCodes.Ldloc, housed));
        code.Add(new CilInstruction(CilOpCodes.Call, routine));
        code.Add(new CilInstruction(CilOpCodes.Ret));

        return entering;
    }

    private int StaticCount()
    {
        return Holder.Fields.Count(field => field.IsStatic && !field.HasFieldRva);
    }

    private static bool Calls(MethodDefinition method, HashSet<MethodDefinition> called)
    {
        foreach (var instruction in method.CilMethodBody!.Instructions)
            if (instruction.Operand is MethodDefinition callee && called.Contains(callee))
                return true;

        return false;
    }
}
