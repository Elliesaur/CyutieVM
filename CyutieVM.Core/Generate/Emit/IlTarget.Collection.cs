using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Emit.Memory;

namespace CyutieVM.Core.Generate.Emit;

internal sealed partial class IlTarget
{
    private const int RoutineValues = 8;

    /// <summary>
    /// Gets or sets the collected heap this engine allocates from. <c>null</c> means the heap is static.
    /// </summary>
    public ManagedHeap? Collected { get; set; }

    /// <summary>
    /// Gets or sets what drops the numbers this engine keeps of its readings. <c>null</c> means it keeps them.
    /// </summary>
    public KeptNumbers? Kept { get; set; }

    /// <summary>Gets or sets whether the table of host objects forgets what no location refers to.</summary>
    public bool Forgets { get; set; }

    /// <summary>
    /// Gets or sets whether the table of host objects requests a collection through the next allocation.
    /// </summary>
    public bool Defers { get; set; }

    private readonly List<(EngineSpinLock Gate, bool Releases)> _parkedWaiters = [];

    /// <summary>
    /// Marks a gate as acquired across code that can wait for a collection. Threads that wait for it park.
    /// </summary>
    public void WaitsParked(EngineSpinLock gate, bool releasesTheIsolatingGate = false)
    {
        _parkedWaiters.Add((gate, releasesTheIsolatingGate));
    }

    public void ParkWaitingGates()
    {
        if (_blocks is not { } blocks) return;

        foreach (var (gate, releases) in _parkedWaiters) gate.WaitParked(blocks.Parks, blocks.Unparks, releases ? blocks.Gate : null);
    }

    public ActivationBlocks? Blocks => _blocks;

    /// <summary>
    /// Parks a thread around every host call a routine makes and unparks it where a receiver takes a fault.
    /// </summary>
    public void ParkAtEveryHostCall(IMethodDescriptor exempt)
    {
        var blocks = _blocks ?? throw new EmissionException("This target's entries are not isolated and nothing "
            + "parks.");
        var parks = blocks.Parks ?? throw new EmissionException("These blocks are registered with no heap.");
        var unparks = blocks.Unparks ?? throw new EmissionException("These blocks are registered with no heap.");

        HashSet<string> crossed = new(StringComparer.Ordinal);
        foreach (var host in _hostCalls.Values)
            if (!SameMember(host, exempt) && host.FullName is { } named)
                crossed.Add(named);

        foreach (var routine in _routines.Values)
        {
            if (routine.CilMethodBody is not { } body) continue;

            var code = body.Instructions;
            code.ExpandMacros();
            UnparkedAtEveryReceiver(body, unparks);

            for (var at = 0; at < code.Count; at++)
            {
                var instruction = code[at];
                if (instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)) continue;
                if (instruction.Operand is not IMethodDescriptor callee || callee.FullName is not { } name) continue;
                if (!crossed.Contains(name)) continue;

                var call = new CilInstruction(instruction.OpCode, instruction.Operand);
                instruction.OpCode = CilOpCodes.Call;
                instruction.Operand = parks;
                code.Insert(at + 1, call);
                code.Insert(at + 2, new CilInstruction(CilOpCodes.Call, unparks));
                at += 2;
            }
        }
    }

    /// <summary>
    /// Writes the hand-over of every one-value location a form keeps of its own with a few values per routine.
    /// </summary>
    public void WriteEveryStateWord(
        CilInstructionCollection il,
        CilLocalVariable? block,
        Func<CilMethodBody, Action<CilInstructionCollection>> createPass)
    {
        List<Action<CilInstructionCollection>> loads = [];
        foreach (var state in _holds)
        {
            if (state.Addressed || state.Type.Bits != 64 || _laidOnce.Contains(state)) continue;

            if (_blocks is { } blocks && blocks.Contains(state))
            {
                if (block is null) continue;

                var holding = blocks.Holding(state);
                loads.Add(code =>
                {
                    code.Add(CilOpCodes.Ldarg_0);
                    code.Add(CilOpCodes.Ldfld, holding);
                });
            }
            else
            {
                if (block is not null || !_fields.TryGetValue(state, out var field) || !Holder.Fields.Contains(field))
                    continue;

                loads.Add(code => SitedIn(state, code, code.Add(CilOpCodes.Ldsfld, field)));
            }
        }

        var corlib = _module.CorLibTypeFactory;
        for (var from = 0; from < loads.Count; from += RoutineValues)
        {
            var signature = block is null
                ? MethodSignature.CreateStatic(corlib.Void)
                : MethodSignature.CreateStatic(corlib.Void, [block.VariableType]);
            var routine = new MethodDefinition(CreateName(), EngineAccess.Member, signature);
            var body = new CilMethodBody { InitializeLocals = true };
            routine.CilMethodBody = body;
            Holder.Methods.Add(routine);

            var hands = createPass(body);
            foreach (var load in loads.Skip(from).Take(RoutineValues))
            {
                load(body.Instructions);
                hands(body.Instructions);
            }

            body.Instructions.Add(CilOpCodes.Ret);

            if (block is not null) il.Add(CilOpCodes.Ldloc, block);
            il.Add(CilOpCodes.Call, routine);
        }
    }

    /// <summary>Returns whether a host body can load the value of the location declared under a name.</summary>
    public bool HasState(string name, bool withABlock)
    {
        if (Named(name) is not { } state) return false;
        if (_blocks is { } blocks && blocks.Contains(state)) return withABlock;

        return _fields.TryGetValue(state, out var field) && Holder.Fields.Contains(field);
    }

    public void LoadState(CilInstructionCollection il, string name, CilLocalVariable? block)
    {
        var state = Named(name) ?? throw new EmissionException($"This target declares no location '{name}'.");
        if (_blocks is { } blocks && blocks.Contains(state))
        {
            if (state.Addressed)
                throw new EmissionException($"'{name}' is a run a block keeps and only its first value is loaded.");

            il.Add(CilOpCodes.Ldloc, block ?? throw new EmissionException($"'{name}' needs a block but none was "
                + "given."));
            il.Add(CilOpCodes.Ldfld, blocks.Holding(state));

            return;
        }

        SitedIn(state, il, il.Add(CilOpCodes.Ldsfld, FieldFor(state)));
        if (!state.Addressed) return;

        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Ldelem_I8);
    }

    private void SitedIn(ApiState state, CilInstructionCollection il, CilInstruction load)
    {
        var method = il.Owner.Owner ?? throw new EmissionException($"The body that reads {state} has no owning member.");

        _sites.Add(new StateSite(method, state, [load], false));
    }

    private ApiState? Named(string name)
    {
        ApiState? found = null;
        foreach (var state in _holds)
        {
            if (!string.Equals(state.Name, name, StringComparison.Ordinal)) continue;
            if (found is not null) return null;

            found = state;
        }

        return found;
    }

    private static void UnparkedAtEveryReceiver(CilMethodBody body, IMethodDescriptor unparks)
    {
        var code = body.Instructions;
        HashSet<CilInstruction> unparked = [];
        foreach (var handler in body.ExceptionHandlers)
        {
            if (handler.HandlerType is not CilExceptionHandlerType.Exception) continue;
            if (handler.HandlerStart is not CilInstructionLabel { Instruction: { } first }) continue;
            if (!unparked.Add(first)) continue;

            var moved = new CilInstruction(first.OpCode, first.Operand);
            first.OpCode = CilOpCodes.Call;
            first.Operand = unparks;
            code.Insert(code.IndexOf(first) + 1, moved);
        }
    }

    private static bool SameMember(IMethodDescriptor left, IMethodDescriptor right)
    {
        return ReferenceEquals(left, right)
               || string.Equals(left.FullName, right.FullName, StringComparison.Ordinal);
    }
}
