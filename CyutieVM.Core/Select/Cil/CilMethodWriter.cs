using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.EGraph.Extraction;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Select.Lowering;
using CyutieVM.Core.Select.Lowering.Terminators;

namespace CyutieVM.Core.Select.Cil;

internal sealed partial class CilMethodWriter
{
    private readonly IReadOnlyDictionary<Block, BlockCode> _blockCodes;
    private readonly Extractor _extractor;
    private readonly Dictionary<Block, CilInstructionLabel> _labels = [];
    private readonly ValueLocals _locals;
    private readonly MachineCalls? _calls;
    private readonly MachineHostCalls? _hostCalls;
    private readonly MachineFaults? _faults;
    private readonly MachineMemory? _memory;
    private readonly ModuleDefinition _module;
    private readonly IReadOnlyList<Block> _order;

    private readonly Dictionary<EClassId, CilLocalVariable> _settled = [];

    private readonly HashSet<SsaValue> _arrived = [];

    private (SsaValue Value, CilLocalVariable Home)? _receiver;

    private readonly Dictionary<int, CilLocalVariable> _cells = [];

    private const int CellRounds = 8;

    private readonly Dictionary<Block, IReadOnlyDictionary<EClassId, ENode>> _choices = [];

    private readonly int _receivers;

    private readonly MethodDefinition? _own;

    private readonly SsaContext _ssa;
    private readonly TerminatorReader _terminators;
    private readonly IReadOnlyList<IReadOnlyList<CilInstruction>> _values;

    private readonly IReadOnlyList<TypeSignature?> _valueTypes;
    private readonly List<CilInstruction> _written = [];

    private CilInstructionLabel? _pending;

    private bool _naming;

    private readonly IReadOnlyDictionary<int, TypeSignature>? _learned;

    private CilMethodWriter(
        LoweredMethod lowered,
        ModuleDefinition module,
        Extractor extractor,
        int arguments,
        MachineMemory? memory,
        MachineFaults? faults,
        MachineHostCalls? hostCalls,
        MachineCalls? calls,
        MethodDefinition? own,
        IReadOnlyDictionary<int, TypeSignature>? cells = null)
    {
        _learned = cells;
        _ssa = lowered.Ssa;
        _blockCodes = lowered.BlockCodes;
        _order = lowered.Order;
        _module = module;
        _extractor = extractor;
        _terminators = new TerminatorReader(lowered.Ssa);
        _locals = new ValueLocals(module, own);
        _memory = memory;
        _faults = faults;
        _hostCalls = hostCalls;
        _calls = calls;

        // In a method's own signature the receiver is argument zero and shifts every parameter by one. The wrapper
        // convention has value zero as argument zero.
        _own = own;
        _receivers = own is { IsStatic: false } ? 1 : 0;

        var slots = new List<IReadOnlyList<CilInstruction>>(arguments);
        var slotTypes = new List<TypeSignature?>(arguments);
        for (var slot = 0; slot < arguments; slot++)
        {
            slots.Add([BySlot(own, _receivers, slot)]);
            slotTypes.Add(SlotType(own, _receivers, slot));
        }

        _values = slots;
        _valueTypes = slotTypes;
    }

    public static WrittenMethod Write(
        LoweredMethod lowered,
        ModuleDefinition module,
        Extractor extractor,
        int arguments,
        MachineMemory? memory = null,
        MachineFaults? faults = null,
        MachineHostCalls? hostCalls = null,
        MachineCalls? calls = null,
        MethodDefinition? own = null)
    {
        // The first pass only learns the types of cells and its output is discarded.
        var learner = new CilMethodWriter(
            lowered, module, extractor, arguments, memory, faults, hostCalls, calls, own);

        IReadOnlyDictionary<int, TypeSignature>? learned = null;
        try
        {
            learner.Run();
            learned = learner.CellTypes();
        }
        catch (Exception raised) when (raised is UnsupportedIlException or NotSupportedException
                                           or InvalidOperationException or IndexOutOfRangeException)
        {
            learned = learner.CellTypes();
        }

        var writer = new CilMethodWriter(
            lowered, module, extractor, arguments, memory, faults, hostCalls, calls, own, learned);
        writer.Run();

        return new WrittenMethod(writer._written, writer._locals.Declared);
    }

    private void Run()
    {
        EmitArgumentArrivals();

        // Extracts every block before writing any because a cell written in one block is read in another.
        foreach (var block in _order)
        {
            var bc = _blockCodes[block];
            bc.Graph.Rebuild();
            _choices[block] = _extractor.ExtractMulti(bc.Graph, BlockRoots.ForExtraction(bc));
        }

        // Repeats because each pass types the cells filled from cells the previous pass typed.
        _naming = true;
        if (_learned is not null)
            foreach (var (offset, carries) in _learned)
                Cell(offset, carries);

        for (var round = 0; round < CellRounds && LearnCellTypes(); round++)
        {
        }

        _naming = false;

        ResolveHomes();

        foreach (var block in _order) EmitBlock(block);

        if (_receiver is not null)
            throw new UnsupportedIlException(null,
                "This constructor chains to a base constructor that nothing in the written body calls. Its receiver "
                + "was never homed.");
    }

    private void ResolveHomes()
    {
        foreach (var block in _order)
        {
            var bc = _blockCodes[block];
            var choices = _choices[block];

            foreach (var (value, homed) in BlockRoots.Homed(bc))
                if (!_arrived.Contains(value))
                    _locals.Of(value, StoredType(bc, choices, homed));
        }
    }

    private IReadOnlyDictionary<int, TypeSignature> CellTypes()
    {
        Dictionary<int, TypeSignature> found = [];
        foreach (var (offset, local) in _cells) found[offset] = local.VariableType;

        return found;
    }

    private bool LearnCellTypes()
    {
        var learned = false;
        foreach (var block in _order)
        {
            var bc = _blockCodes[block];
            var choices = _choices[block];
            var reader = new CilWriter(_module, bc.Graph, _values, choices, _memory, _faults,
                _hostCalls, _calls, bc.InstructionTable, Cell, _valueTypes);

            foreach (var (_, node) in choices)
            {
                var (offset, carries) = reader.CellWritten(node);
                if (offset < 0) continue;

                // Registers the cell for any type including a 64-bit value.
                var before = Cell(offset, null).VariableType;
                if (!SignatureComparer.Default.Equals(before, Cell(offset, carries).VariableType))
                    learned = true;
            }
        }

        return learned;
    }

    private void EmitArgumentArrivals()
    {
        var read = new HashSet<SsaValue>();
        foreach (var (_, bc) in _blockCodes)
        foreach (var (value, _) in bc.Inputs)
            if (value.IsEntry && value.Variable.IsParameter)
                read.Add(value);

        var chained = ChainsToBase();
        foreach (var value in _ssa.Definitions)
        {
            if (!read.Remove(value)) continue;

            var home = _locals.Of(value);
            _arrived.Add(value);

            // A constructor's receiver is copied only after the base constructor call.
            if (chained && value.Variable.Index < 0)
            {
                _receiver = (value, home);
                continue;
            }

            Add(BySignature(_own, value.Variable.Index));
            StoreInto(home, SignatureType(_own, value.Variable.Index));
        }
    }

    private bool ChainsToBase()
    {
        if (_own is not { IsConstructor: true, IsStatic: false } own) return false;
        if (own.DeclaringType is null or { IsValueType: true }) return false;
        if (own.CilMethodBody is not { } body) return false;

        foreach (var instruction in body.Instructions)
            if (CallsConstructor(instruction))
                return true;

        return false;
    }

    private static bool CallsConstructor(CilInstruction instruction)
    {
        return instruction.OpCode.Code == CilCode.Call
               && instruction.Operand is IMethodDescriptor called && called.Name == ".ctor";
    }

    private void Arrive((SsaValue Value, CilLocalVariable Home) held)
    {
        _receiver = null;
        Add(BySignature(_own, held.Value.Variable.Index));
        StoreInto(held.Home, SignatureType(_own, held.Value.Variable.Index));
    }

    private static TypeSignature? SignatureType(MethodDefinition? own, int index)
    {
        if (own is null) return null;
        if (index < 0) return own.DeclaringType?.ToTypeSignature(own.DeclaringType.IsValueType);

        return index < own.Parameters.Count ? own.Parameters[index].ParameterType : null;
    }

    private static TypeSignature? SlotType(MethodDefinition? own, int receivers, int slot)
    {
        if (own is null) return null;
        if (receivers == 1 && slot == 0)
            return own.DeclaringType?.ToTypeSignature(own.DeclaringType.IsValueType);

        var declared = slot - receivers;
        return declared >= 0 && declared < own.Parameters.Count
            ? own.Parameters[declared].ParameterType
            : null;
    }

    private static CilInstruction BySlot(MethodDefinition? own, int receivers, int slot)
    {
        if (own is null) return new CilInstruction(CilOpCodes.Ldarg, slot);
        if (receivers == 1 && slot == 0)
            return new CilInstruction(CilOpCodes.Ldarg, own.Parameters.ThisParameter!);

        var declared = slot - receivers;

        return declared >= 0 && declared < own.Parameters.Count
            ? new CilInstruction(CilOpCodes.Ldarg, own.Parameters[declared])
            : new CilInstruction(CilOpCodes.Ldarg, slot);
    }

    private static CilInstruction BySignature(MethodDefinition? own, int index)
    {
        if (own is null) return new CilInstruction(CilOpCodes.Ldarg, index);
        if (index < 0) return new CilInstruction(CilOpCodes.Ldarg, own.Parameters.ThisParameter!);

        return index < own.Parameters.Count
            ? new CilInstruction(CilOpCodes.Ldarg, own.Parameters[index])
            : new CilInstruction(CilOpCodes.Ldarg, index);
    }

    private void EmitBlock(Block block)
    {
        var bc = _blockCodes[block];

        // A read of the receiver before the base call would read an unassigned local.
        if (_receiver is { } waiting && bc.Inputs.ContainsKey(waiting.Value))
            throw new UnsupportedIlException(null,
                $"Block IL_{block.Offset:X4} reads this constructor's receiver before the call to the base constructor "
                + "and nothing here can home it.");

        _pending = LabelOf(block);

        var choices = _choices[block];
        var expressions =
            new CilWriter(_module, bc.Graph, _values, choices, _memory, _faults, _hostCalls, _calls,
                bc.InstructionTable, _own is not null && _memory is null ? Cell : null, _valueTypes);
        EmitEffects(block, bc, choices, expressions);

        // A value that arrived in its local is not stored again. The entry block lists a parameter as an output when a
        // later block reads it.
        var outputs = new List<(SsaValue Value, EClassId Class)>();
        foreach (var homed in BlockRoots.Homed(bc))
            if (!_arrived.Contains(homed.Value))
                outputs.Add(homed);

        foreach (var (value, output) in outputs)
        {
            WriteExpression(expressions, bc, output);

            // The writer's result type comes first because it covers merges, carried values and array references that
            // the table misses.
            StoreInto(
                _locals.Of(value, expressions.ResultType ?? StoredType(bc, choices, output)),
                expressions.ResultType);
        }

        EmitTerminator(block, bc, choices, expressions);
    }

    private CilLocalVariable Cell(int offset, TypeSignature? carries)
    {
        // Only the naming pass may create a cell for a read with no known type.
        if (!_naming && carries is null && !_cells.ContainsKey(offset))
            throw new UnsupportedIlException(null,
                $"The cell at {offset} is read but no write in this body gives its type. Nothing here can say whether "
                + "a 64-bit value holds it.");

        if (!_cells.TryGetValue(offset, out var held))
        {
            held = _locals.Fresh();
            _cells[offset] = held;
        }

        // A later write may give the type because layout order decides whether the read or the write comes first.
        if (carries is null) return held;

        if (held.VariableType.ElementType is ElementType.I8 or ElementType.U8)
        {
            held.VariableType = carries;
            return held;
        }

        // The frame planner may give one cell to two values with disjoint lifetimes. A local of one type cannot hold
        // both kinds.
        if (!SignatureComparer.Default.Equals(held.VariableType, carries))
            throw new UnsupportedIlException(null,
                $"Two values of different types are stored in the cell at {offset} but a local of one type cannot hold "
                + "both.");

        return held;
    }

    private void StoreInto(CilLocalVariable local, TypeSignature? returned)
    {
        if (_own is null)
        {
        }
        else if (local.VariableType is { IsValueType: false } reference
                 && reference.ElementType != ElementType.Void)
        {
            Null(local);
        }
        else if (Narrowing(local.VariableType) is { } narrowed)
        {
            Add(new CilInstruction(narrowed));
        }
        else if (Widening(local.VariableType, returned) is { } widened)
        {
            Add(new CilInstruction(widened));
        }

        Add(new CilInstruction(CilOpCodes.Stloc, local));
    }

    private void Null(CilLocalVariable local)
    {
        if (_written.Count == 0) return;

        if (_written[^1] is { OpCode.Code: CilCode.Ldc_I8, Operand: 0L } zero)
        {
            zero.ReplaceWith(CilOpCodes.Ldnull);

            return;
        }

        if (!CilWriter.LeavesWord(_written[^1])) return;

        throw new UnsupportedIlException(null,
            $"A 64-bit value is stored in '{local.VariableType}' but only a literal zero can represent a reference.");
    }

    private static CilOpCode? Widening(TypeSignature? slot, TypeSignature? returned)
    {
        if (slot?.ElementType is not (ElementType.I8 or ElementType.U8)) return null;

        return returned?.ElementType switch
        {
            ElementType.I1 or ElementType.I2 or ElementType.I4 or ElementType.I => CilOpCodes.Conv_I8,
            ElementType.U1 or ElementType.U2 or ElementType.U4 or ElementType.Char
                or ElementType.Boolean or ElementType.U => CilOpCodes.Conv_U8,
            _ => null
        };
    }

    private void WriteExpression(CilWriter expressions, BlockCode bc, EClassId root)
    {
        var arrived = new Dictionary<EClassId, CilLocalVariable>();
        foreach (var (value, input) in bc.Inputs) arrived[input] = _locals.Of(value);
        foreach (var (link, settled) in _settled) arrived[link] = settled;

        foreach (var instruction in expressions.Write(root, arrived)) Add(instruction);
        _locals.AdoptLocals(expressions.Locals);
    }

    private void EmitEffects(
        Block block,
        BlockCode bc,
        IReadOnlyDictionary<EClassId, ENode> choices,
        CilWriter expressions)
    {
        _settled.Clear();

        var chain = new List<EClassId>();
        var effect = bc.Graph.Find(bc.Effect);
        while (choices[effect].Op != ENodeOp.Effect)
        {
            var node = choices[effect];
            if (!Sequenced(node.Op))
                throw new UnsupportedIlException(null,
                    $"The untyped IL writer does not yet write the {node.Op} in block IL_{block.Offset:X4}. The method "
                    + "falls back to keep the effect.");

            chain.Add(effect);
            effect = bc.Graph.Find(node.Children[^1]);
        }

        chain.Reverse();
        foreach (var link in chain)
        {
            WriteExpression(expressions, bc, link);
            if (!PushesValue(choices[link], bc)) continue;

            var settled = _locals.Fresh(expressions.ResultType ?? StoredType(bc, choices, link));
            StoreInto(settled, expressions.ResultType);
            _settled[link] = settled;
        }
    }

    private static bool Sequenced(ENodeOp op)
    {
        return op is ENodeOp.Load or ENodeOp.Store or ENodeOp.RaiseIf or ENodeOp.NullCheck
            or ENodeOp.BoundsCheck or ENodeOp.CastCheck or ENodeOp.FaultingValue or ENodeOp.Syscall
            or ENodeOp.Stored;
    }

    private static bool PushesValue(ENode node, BlockCode code)
    {
        if (node.Op == ENodeOp.Stored) return code.InstructionTable.Instruction(node.Aux).GetStackPushCount() > 0;

        return node.Op is not (ENodeOp.Store or ENodeOp.RaiseIf);
    }

    private TypeSignature? StoredType(
        BlockCode code, IReadOnlyDictionary<EClassId, ENode> choices, EClassId id)
    {
        var chosen = choices[code.Graph.Find(id)];
        if (chosen.Op != ENodeOp.Stored) return null;

        // Literals take the types of this module because a rule has no module to name them.
        return code.InstructionTable.Instruction(chosen.Aux).OpCode.Code switch
        {
            CilCode.Ldstr => _module.CorLibTypeFactory.String,
            CilCode.Ldnull => _module.CorLibTypeFactory.Object,

            // A length is widened to 64 bits because every use expects that width.
            CilCode.Ldlen => _module.CorLibTypeFactory.UInt64,

            // The type of an array read comes from the array in the node's first operand.
            CilCode.Ldelem_Ref => Referenced(code, choices, chosen),
            CilCode.Box => _module.CorLibTypeFactory.Object,
            CilCode.Ldind_Ref => throw new UnsupportedIlException(null,
                "A reference read through a pointer has no known type. The collector would not see it in a local."),
            _ => code.InstructionTable.GetResult(chosen.Aux)
        };
    }

    private TypeSignature Referenced(
        BlockCode code, IReadOnlyDictionary<EClassId, ENode> choices, ENode node)
    {
        if (node.Children.Length > 0
            && StoredType(code, choices, node.Children[0]) is SzArrayTypeSignature array)
            return array.BaseType;

        throw new UnsupportedIlException(null,
            "A reference read out of an array of unknown type cannot be stored because the collector would not see it "
            + "in the local.");
    }

    private CilInstructionLabel LabelOf(Block block)
    {
        if (_labels.TryGetValue(block, out var label)) return label;

        label = new CilInstructionLabel();
        _labels[block] = label;

        return label;
    }

    private void Add(CilInstruction instruction)
    {
        if (_pending is { } waiting)
        {
            waiting.Instruction = instruction;
            _pending = null;
        }

        _written.Add(instruction);

        if (_receiver is { } held && CallsConstructor(instruction)) Arrive(held);
    }
}
