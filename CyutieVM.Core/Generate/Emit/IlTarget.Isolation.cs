using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Generate.Emit.Memory;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit;

// Once every body is written, each location an activation keeps moves into a block that an entry claims. Every routine
// takes that block as its last parameter and every member the host reaches claims or joins one.
internal sealed partial class IlTarget
{
    private static readonly HashSet<Requirement> Sharing =
        [Requirement.ExtentAndLifetime, Requirement.Suspension, Requirement.Identity];

    private readonly IsolationShape? _isolation;
    private readonly MethodDefinition? _opened;
    private ActivationBlocks? _blocks;

    public TypeSignature? BlockObject => _blocks?.Block;

    /// <summary>Gets the members that claim, make and release a block.</summary>
    public IReadOnlyList<MethodDefinition> BlockMachinery => _blocks?.Machinery ?? [];

    public IMethodDescriptor Entered(ApiMethod routine)
    {
        var method = Realises(routine);
        if (_housedEntries.TryGetValue(method, out var housed)) return housed;
        if (_isolation is null) return method;

        return (_blocks ?? throw new EmissionException("An entry is read before this target's entries are isolated."))
            .Entering(method);
    }

    public void Isolate(
        IsolatedSpace space, IReadOnlyCollection<ApiMethod> entries, IReadOnlySet<ApiMethod> returningReferences)
    {
        if (_isolation is not { } shape)
            throw new EmissionException("This target gives no entry a block and there is nothing to isolate.");

        if (_body is not null) throw new EmissionException($"{_body.Routine} is open and not every body is written.");
        if (_blocks is not null) throw new EmissionException("This target's entries are already isolated.");

        var spaces = space.Spaces.ToDictionary(one => one.Space, one => one.Owned);
        HashSet<ApiState> divided = [.. space.Spaces.Where(one => one.Owned.Count > 0).Select(one => one.Space)];
        List<(ApiState State, TypeSignature Element, int? Locations)> held = [];
        HashSet<ApiState> pages = [];
        foreach (var state in _holds)
        {
            if (spaces.ContainsKey(state) || !Keep(state)) continue;

            held.Add((state, Signature(state.Type), state.Locations));
            if (_paged.Contains(state)) pages.Add(state);
        }

        foreach (var (array, runs) in spaces)
            if (divided.Contains(array))
                held.Add((array, Signature(array.Type), Slots(runs)));

        Dictionary<ApiState, ApiState> reaching = [];
        foreach (var (run, reach) in _reaches)
            if (!spaces.ContainsKey(run) && !IsPaged(run) && Keep(run) && Keep(reach))
                reaching[run] = reach;

        var blocks = ActivationBlocks.Declared(this, shape, held, divided, reaching, pages);
        _blocks = blocks;
        if (Collected is { } heap) blocks.Collects(heap);
        blocks.RecordReferenceResults([.. returningReferences.Select(Realises)]);

        List<MethodDefinition> routines = [];
        Dictionary<MethodDefinition, CilLocalVariable> members = [];
        foreach (var method in _routines.Values)
        {
            if (method.IsStatic)
            {
                method.Signature!.ParameterTypes.Add(blocks.Block);
                method.Parameters.PullUpdatesFromMethodSignature();
                routines.Add(method);

                continue;
            }

            if (method.CilMethodBody is not { } body) continue;

            var block = new CilLocalVariable(blocks.Block);
            body.LocalVariables.Add(block);
            members[method] = block;
        }

        Dictionary<ApiState, (MethodDefinition Reads, MethodDefinition Writes)> accessors = [];
        foreach (var array in divided) accessors[array] = Accessors(array, spaces[array], blocks);

        var inserted = new Dictionary<MethodDefinition, Dictionary<CilInstruction, List<CilInstruction>>>();

        foreach (var site in _sites)
            Rewritten(site, spaces, accessors, blocks, members, inserted);

        HashSet<MethodDefinition> called = [.. routines];
        foreach (var method in routines) MoveBlock(method, called, members, inserted);
        foreach (var method in members.Keys) MoveBlock(method, called, members, inserted);

        foreach (var (method, after) in inserted) Inserted(method, after);

        Joined(called, members, blocks);

        foreach (var method in Gated(called)) blocks.Gated(method);
        foreach (var (member, block) in members) blocks.Entered(member, block);
        if (_handles is not null) blocks.Gated(_handles.Interns);
        foreach (var entry in entries) blocks.Entering(Realises(entry));

        Dropped(held, spaces.Keys);

        blocks.Write(_opened ?? throw new EmissionException("No callee was declared for opening an entry."));
    }

    /// <summary>
    ///     Hides what each thread keeps of its own if the form does. It has to follow every pass that reads it.
    /// </summary>
    public void HideBlocks()
    {
        if (_isolation is not { Words: not BlockWords.Plain } shape || _blocks is not { } blocks) return;

        blocks.Hide(
            shape.Words,
            shape.Order,
            [.. Declared.SelectMany(type => type.Methods).Where(method => method.CilMethodBody is not null)]);
    }

    private MethodDefinition CreateOpenSide()
    {
        var opened = new MethodDefinition(
            CreateName(), EngineAccess.Member, MethodSignature.CreateStatic(_module.CorLibTypeFactory.Void));

        Holder.Methods.Add(opened);
        _supplied[ActivationBlocks.OpenSideName] = opened;

        return opened;
    }

    private bool Keep(ApiState state)
    {
        if (_laidOnce.Contains(state) || _exchanged.Contains(state) || _claimedRuns.Contains(state)) return false;

        return !(_declaredFor.TryGetValue(state, out var served) && served is { } by && Sharing.Contains(by));
    }

    private static int Slots(IReadOnlyList<(long From, long Locations)> owned)
    {
        long slots = 1;
        foreach (var (_, locations) in owned) slots += locations;

        return slots <= int.MaxValue
            ? (int)slots
            : throw new EmissionException($"An entry keeps {slots} positions of the space and no run contains that "
                + "many.");
    }

    private static long? Slotted(IReadOnlyList<(long From, long Locations)> owned, long address)
    {
        long slot = 1;
        foreach (var (from, locations) in owned)
        {
            if (address >= from && address < from + locations) return slot + address - from;

            slot += locations;
        }

        return null;
    }

    private void Rewritten(
        StateSite site,
        IReadOnlyDictionary<ApiState, IReadOnlyList<(long From, long Locations)>> spaces,
        IReadOnlyDictionary<ApiState, (MethodDefinition Reads, MethodDefinition Writes)> accessors,
        ActivationBlocks blocks,
        IReadOnlyDictionary<MethodDefinition, CilLocalVariable> members,
        Dictionary<MethodDefinition, Dictionary<CilInstruction, List<CilInstruction>>> inserted)
    {
        var state = site.State;
        var isSpace = spaces.TryGetValue(state, out var runs);
        if (isSpace ? runs!.Count == 0 : !Keep(state)) return;

        var written = site.Written;
        var method = site.Method;

        if (!isSpace)
        {
            Reached(site, blocks.Holding(state), members, inserted);

            return;
        }

        var index = written[1];
        var converted = written.Count == (site.Writes ? 5 : 4);
        var element = written[^1];
        if (Fixed(index) is { } address)
        {
            if (Slotted(runs!, address) is not { } slot) return;

            var page = (int)(slot >> ActivationBlocks.PageShift);
            blocks.WritePage(state, page);
            Becomes(written[0], Loading(method, members));
            After(inserted, method, written[0], new CilInstruction(CilOpCodes.Ldfld, blocks.Holding(state)));
            After(inserted, method, written[0], new CilInstruction(CilOpCodes.Ldc_I4, page));
            After(inserted, method, written[0], new CilInstruction(CilOpCodes.Ldelem_Ref));
            Fix(index, slot & (ActivationBlocks.PageSize - 1));

            if (IsPaged(state))
            {
                element.OpCode = site.Writes ? Writing(state.Type) : Reading(state.Type);
                element.Operand = null;
            }

            return;
        }

        var (reads, writes) = accessors.TryGetValue(state, out var reached)
            ? reached
            : throw new EmissionException("The space is reached by no accessor.");
        written[0].OpCode = CilOpCodes.Nop;
        written[0].Operand = null;
        if (!converted) After(inserted, method, index, new CilInstruction(CilOpCodes.Conv_I));

        Becomes(element, Loading(method, members));
        After(inserted, method, element, new CilInstruction(CilOpCodes.Call, site.Writes ? writes : reads));
    }

    private static void Reached(
        StateSite site,
        FieldDefinition field,
        IReadOnlyDictionary<MethodDefinition, CilLocalVariable> members,
        Dictionary<MethodDefinition, Dictionary<CilInstruction, List<CilInstruction>>> inserted)
    {
        var written = site.Written;
        var method = site.Method;

        if (site.Writes && !site.State.Addressed)
        {
            var value = written[0];
            var copied = new CilInstruction(value.OpCode, value.Operand);
            Becomes(value, Loading(method, members));
            After(inserted, method, value, copied);
            written[1].OpCode = CilOpCodes.Stfld;
            written[1].Operand = field;

            return;
        }

        Becomes(written[0], Loading(method, members));
        After(inserted, method, written[0], new CilInstruction(CilOpCodes.Ldfld, field));
    }

    private static void MoveBlock(
        MethodDefinition method,
        IReadOnlySet<MethodDefinition> called,
        IReadOnlyDictionary<MethodDefinition, CilLocalVariable> members,
        Dictionary<MethodDefinition, Dictionary<CilInstruction, List<CilInstruction>>> inserted)
    {
        if (method.CilMethodBody is not { } body) return;

        foreach (var instruction in body.Instructions.ToArray())
        {
            if (instruction.Operand is not MethodDefinition callee || !called.Contains(callee)) continue;

            if (instruction.OpCode.Code is not CilCode.Call)
                throw new EmissionException(
                    $"'{method.Name}' reaches the routine '{callee.Name}' other than by calling it and no block "
                    + "reaches it.");

            var copied = new CilInstruction(CilOpCodes.Call, callee);
            Becomes(instruction, Loading(method, members));
            After(inserted, method, instruction, copied);
        }
    }

    private void Joined(
        IReadOnlySet<MethodDefinition> called,
        IReadOnlyDictionary<MethodDefinition, CilLocalVariable> members,
        ActivationBlocks blocks)
    {
        List<MethodDefinition> callers = [];
        foreach (var type in Declared)
        foreach (var method in type.Methods)
            if (!called.Contains(method) && !members.ContainsKey(method) && method.CilMethodBody is not null)
                callers.Add(method);

        foreach (var method in callers)
        foreach (var instruction in method.CilMethodBody!.Instructions)
        {
            if (instruction.Operand is not MethodDefinition callee || !called.Contains(callee)) continue;

            if (instruction.OpCode.Code is not CilCode.Call)
                throw new EmissionException(
                    $"'{method.Name}' reaches the routine '{callee.Name}' other than by calling it and no block "
                    + "reaches it.");

            instruction.Operand = blocks.Joining(callee);
        }
    }

    private IReadOnlyCollection<MethodDefinition> Gated(IReadOnlySet<MethodDefinition> called)
    {
        HashSet<MethodDefinition> gated = [];
        foreach (var site in _sites)
        {
            if (!site.Writes || Keep(site.State) || _laidOnce.Contains(site.State)) continue;
            if (_claimedRuns.Contains(site.State)) continue;
            if (called.Contains(site.Method)) gated.Add(site.Method);
        }

        return gated;
    }

    private void Dropped(
        IReadOnlyList<(ApiState State, TypeSignature Element, int? Locations)> held, IReadOnlyCollection<ApiState> spaces)
    {
        var initialiser = Holder.GetStaticConstructor();
        foreach (var (state, _, _) in held)
        {
            if (spaces.Contains(state)) continue;

            var field = _fields[state];
            Holder.Fields.Remove(field);
            if (initialiser?.CilMethodBody is not { } body) continue;

            var code = body.Instructions;
            for (var at = 2; at < code.Count; at++)
            {
                if (code[at].OpCode.Code is not CilCode.Stsfld || code[at].Operand != field) continue;

                code.RemoveAt(at);
                code.RemoveAt(at - 1);
                code.RemoveAt(at - 2);

                break;
            }
        }
    }

    private (MethodDefinition Reads, MethodDefinition Writes) Accessors(
        ApiState space, IReadOnlyList<(long From, long Locations)> owned, ActivationBlocks blocks)
    {
        var corlib = _module.CorLibTypeFactory;
        var element = Signature(space.Type);
        var shared = _fields[space];
        var part = blocks.Holding(space);
        var locations = space.Locations
                        ?? throw new EmissionException($"{space} is one location but the space is a run.");

        foreach (var (from, count) in owned)
            if (from < 0 || from + count > locations)
                throw new EmissionException(
                    $"An entry keeps the space from {from} for {count} but the space contains {locations}.");

        var reads = new MethodDefinition(
            CreateName(), EngineAccess.Member, MethodSignature.CreateStatic(element, [corlib.IntPtr, blocks.Block]));

        var writes = new MethodDefinition(
            CreateName(),
            EngineAccess.Member,
            MethodSignature.CreateStatic(corlib.Void, [corlib.IntPtr, element, blocks.Block]));

        Holder.Methods.Add(reads);
        Holder.Methods.Add(writes);
        reads.ImplAttributes |= MethodImplAttributes.AggressiveInlining;
        writes.ImplAttributes |= MethodImplAttributes.AggressiveInlining;

        WriteAccess(reads, owned, shared, part, null, Reading(space.Type), element, IsPaged(space) ? PagedAccess(false, space.Type) : null);
        WriteAccess(writes, owned, shared, part, writes.Parameters[1], Writing(space.Type), element, IsPaged(space) ? PagedAccess(true, space.Type) : null);

        return (reads, writes);
    }

    private void WriteAccess(
        MethodDefinition method,
        IReadOnlyList<(long From, long Locations)> owned,
        FieldDefinition shared,
        FieldDefinition part,
        Parameter? value,
        CilOpCode element,
        TypeSignature kind,
        MethodDefinition? pagedAccess)
    {
        var corlib = _module.CorLibTypeFactory;
        var body = new CilMethodBody { InitializeLocals = true };
        method.CilMethodBody = body;
        var slot = new CilLocalVariable(corlib.Int32);
        var distance = new CilLocalVariable(corlib.Int64);
        var page = new CilLocalVariable(kind.MakeSzArrayType());
        var blank = new CilLocalVariable(kind);
        body.LocalVariables.Add(slot);
        body.LocalVariables.Add(distance);
        body.LocalVariables.Add(page);
        body.LocalVariables.Add(blank);

        var code = body.Instructions;
        var address = method.Parameters[0];
        var block = method.Parameters[^1];
        var sharedRun = new CilInstruction(CilOpCodes.Ldsfld, shared);
        var keeps = new CilInstruction(CilOpCodes.Ldarg, block);

        long begins = 1;
        foreach (var (from, count) in owned)
        {
            var past = new CilInstruction(CilOpCodes.Nop);
            code.Add(new CilInstruction(CilOpCodes.Ldarg, address));
            code.Add(new CilInstruction(CilOpCodes.Conv_I8));
            code.Add(new CilInstruction(CilOpCodes.Ldc_I8, from));
            code.Add(new CilInstruction(CilOpCodes.Sub));
            code.Add(new CilInstruction(CilOpCodes.Stloc, distance));
            code.Add(new CilInstruction(CilOpCodes.Ldloc, distance));
            code.Add(new CilInstruction(CilOpCodes.Ldc_I8, count));
            code.Add(new CilInstruction(CilOpCodes.Bge_Un, new CilInstructionLabel(past)));
            code.Add(new CilInstruction(CilOpCodes.Ldloc, distance));
            code.Add(new CilInstruction(CilOpCodes.Ldc_I8, begins));
            code.Add(new CilInstruction(CilOpCodes.Add));
            code.Add(new CilInstruction(CilOpCodes.Conv_I4));
            code.Add(new CilInstruction(CilOpCodes.Stloc, slot));
            code.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(keeps)));
            code.Add(past);

            begins += count;
        }

        code.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(sharedRun)));

        code.Add(keeps);
        code.Add(new CilInstruction(CilOpCodes.Ldfld, part));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, slot));
        code.Add(new CilInstruction(CilOpCodes.Ldc_I4, ActivationBlocks.PageShift));
        code.Add(new CilInstruction(CilOpCodes.Shr));
        code.Add(new CilInstruction(CilOpCodes.Ldelem_Ref));
        code.Add(new CilInstruction(CilOpCodes.Stloc, page));

        var inside = new CilInstruction(CilOpCodes.Ldloc, page);
        if (value is null)
        {
            var absent = new CilInstruction(CilOpCodes.Ldloc, blank);
            code.Add(new CilInstruction(CilOpCodes.Ldloc, page));
            code.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(absent)));
            code.Add(inside);
            code.Add(new CilInstruction(CilOpCodes.Ldloc, slot));
            code.Add(new CilInstruction(CilOpCodes.Ldc_I4, ActivationBlocks.PageSize - 1));
            code.Add(new CilInstruction(CilOpCodes.And));
            code.AddRange(Scattering());
            code.Add(new CilInstruction(element));
            code.Add(new CilInstruction(CilOpCodes.Ret));
            code.Add(absent);
            code.Add(new CilInstruction(CilOpCodes.Ret));
        }
        else
        {
            code.Add(new CilInstruction(CilOpCodes.Ldloc, page));
            code.Add(new CilInstruction(CilOpCodes.Brtrue, new CilInstructionLabel(inside)));
            code.Add(new CilInstruction(CilOpCodes.Ldc_I4, ActivationBlocks.PageSize));
            code.Add(new CilInstruction(CilOpCodes.Newarr, kind.ToTypeDefOrRef()));
            code.Add(new CilInstruction(CilOpCodes.Stloc, page));
            code.Add(new CilInstruction(CilOpCodes.Ldarg, block));
            code.Add(new CilInstruction(CilOpCodes.Ldfld, part));
            code.Add(new CilInstruction(CilOpCodes.Ldloc, slot));
            code.Add(new CilInstruction(CilOpCodes.Ldc_I4, ActivationBlocks.PageShift));
            code.Add(new CilInstruction(CilOpCodes.Shr));
            code.Add(new CilInstruction(CilOpCodes.Ldloc, page));
            code.Add(new CilInstruction(CilOpCodes.Stelem_Ref));
            code.Add(inside);
            code.Add(new CilInstruction(CilOpCodes.Ldloc, slot));
            code.Add(new CilInstruction(CilOpCodes.Ldc_I4, ActivationBlocks.PageSize - 1));
            code.Add(new CilInstruction(CilOpCodes.And));
            code.AddRange(Scattering());
            code.Add(new CilInstruction(CilOpCodes.Ldarg, value));
            code.Add(new CilInstruction(element));
            code.Add(new CilInstruction(CilOpCodes.Ret));
        }

        code.Add(sharedRun);
        code.Add(new CilInstruction(CilOpCodes.Ldarg, address));
        if (pagedAccess is null) code.AddRange(Scattering());
        if (value is not null) code.Add(new CilInstruction(CilOpCodes.Ldarg, value));
        code.Add(pagedAccess is null
            ? new CilInstruction(element)
            : new CilInstruction(CilOpCodes.Call, pagedAccess));
        code.Add(new CilInstruction(CilOpCodes.Ret));
    }

    private static CilInstruction Loading(
        MethodDefinition method, IReadOnlyDictionary<MethodDefinition, CilLocalVariable> members)
    {
        return method.IsStatic
            ? new CilInstruction(CilOpCodes.Ldarg, method.Parameters[^1])
            : new CilInstruction(CilOpCodes.Ldloc, members[method]);
    }

    private static void Becomes(CilInstruction instruction, CilInstruction into)
    {
        instruction.OpCode = into.OpCode;
        instruction.Operand = into.Operand;
    }

    private static void After(
        Dictionary<MethodDefinition, Dictionary<CilInstruction, List<CilInstruction>>> inserted,
        MethodDefinition method,
        CilInstruction instruction,
        CilInstruction added)
    {
        if (!inserted.TryGetValue(method, out var after))
        {
            after = new Dictionary<CilInstruction, List<CilInstruction>>(ReferenceEqualityComparer.Instance);
            inserted[method] = after;
        }

        if (!after.TryGetValue(instruction, out var current))
        {
            current = [];
            after[instruction] = current;
        }

        current.Add(added);
    }

    private static void Inserted(
        MethodDefinition method, IReadOnlyDictionary<CilInstruction, List<CilInstruction>> after)
    {
        var code = method.CilMethodBody!.Instructions;
        List<CilInstruction> laid = [];
        foreach (var instruction in code)
        {
            laid.Add(instruction);
            if (after.TryGetValue(instruction, out var current)) laid.AddRange(current);
        }

        code.Clear();
        foreach (var instruction in laid) code.Add(instruction);

        method.CilMethodBody.SizeBranches();
    }

    private static void Fix(CilInstruction instruction, long number)
    {
        if (instruction.OpCode.Code is CilCode.Ldc_I8)
        {
            instruction.Operand = number;

            return;
        }

        instruction.OpCode = CilOpCodes.Ldc_I4;
        instruction.Operand = checked((int)number);
    }

    private static long? Fixed(CilInstruction instruction)
    {
        if (instruction.IsLdcI4()) return instruction.GetLdcI4Constant();

        return instruction.OpCode.Code is CilCode.Ldc_I8 && instruction.Operand is long word ? word : null;
    }
}
