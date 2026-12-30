using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select;

internal sealed class CilWriter : StackWriter<CilLocalVariable>
{
    private readonly MachineCalls? _calls;
    private readonly InstructionTable? _carried;
    private readonly MachineHostCalls? _hostCalls;
    private readonly MachineFaults? _faults;
    private readonly List<CilLocalVariable> _locals = [];
    private readonly MachineMemory? _memory;
    private readonly Func<int, TypeSignature?, CilLocalVariable>? _cells;
    private readonly ModuleDefinition _module;
    private readonly IReadOnlyList<IReadOnlyList<CilInstruction>> _values;
    private readonly IReadOnlyList<TypeSignature?>? _valueTypes;

    private const int JoinDepth = 4;

    private int _joining;
    private readonly FormChooser? _forms;

    private readonly List<CilInstruction> _written = [];

    public CilWriter(
        ModuleDefinition module,
        EGraph.EGraph graph,
        IReadOnlyList<IReadOnlyList<CilInstruction>> values,
        IReadOnlyDictionary<EClassId, ENode>? chosen = null,
        MachineMemory? memory = null,
        MachineFaults? faults = null,
        MachineHostCalls? hostCalls = null,
        MachineCalls? calls = null,
        InstructionTable? carried = null,
        Func<int, TypeSignature?, CilLocalVariable>? cells = null,
        IReadOnlyList<TypeSignature?>? valueTypes = null,
        FormChooser? forms = null)
        : base(graph, chosen)
    {
        _module = module;
        _values = values;
        _memory = memory;
        _faults = faults;
        _hostCalls = hostCalls;
        _calls = calls;
        _carried = carried;
        _cells = cells;
        _valueTypes = valueTypes;
        _forms = forms;
    }

    /// <summary>Gets the locals the written expression needs. A caller adds them to the body.</summary>
    public IReadOnlyList<CilLocalVariable> Locals => _locals;

    /// <summary>Gets the type of the last expression written when it is not a 64-bit value.</summary>
    public TypeSignature? ResultType { get; private set; }

    public IReadOnlyList<CilInstruction> Write(EClassId root)
    {
        return Write(root, new Dictionary<EClassId, CilLocalVariable>());
    }

    public IReadOnlyList<CilInstruction> Write(
        EClassId root, IReadOnlyDictionary<EClassId, CilLocalVariable> arrived)
    {
        _written.Clear();
        _locals.Clear();
        ResultType = null;
        Walk(root, arrived);
        ResultType = StackType(root);

        return _written;
    }

    internal static bool LeavesWord(CilInstruction instruction)
    {
        return instruction.OpCode.Code is CilCode.Ldc_I8 or CilCode.Conv_I8 or CilCode.Conv_U8
            or CilCode.Add or CilCode.Sub or CilCode.Mul or CilCode.And or CilCode.Or or CilCode.Xor
            or CilCode.Not or CilCode.Neg or CilCode.Shl or CilCode.Shr or CilCode.Shr_Un
            or CilCode.Div or CilCode.Div_Un or CilCode.Rem or CilCode.Rem_Un;
    }

    protected override void Constant(Value value)
    {
        _written.Add(new CilInstruction(CilOpCodes.Ldc_I8, value.AsI64()));
    }

    protected override void Read(int index)
    {
        if (index < 0)
            throw new UnsupportedIlException(null,
                "standalone instance method reads 'this' with no bound receiver");

        if (index >= _values.Count)
            throw new NotSupportedException(
                $"An expression written as IL reads value {index} but {_values.Count} were supplied.");

        foreach (var instruction in _values[index])
            _written.Add(new CilInstruction(instruction.OpCode, instruction.Operand));
    }

    protected override void Operation(ENode node)
    {
        switch (node.Op)
        {
            case ENodeOp.Add: ArithmeticForms.Sum(_forms, _written.Add); break;
            case ENodeOp.Sub: ArithmeticForms.Difference(_forms, _written.Add); break;
            case ENodeOp.Mul: ArithmeticForms.Product(_forms, _written.Add); break;
            case ENodeOp.And: Plain(CilOpCodes.And); break;
            case ENodeOp.Or: Plain(CilOpCodes.Or); break;
            case ENodeOp.Xor: ArithmeticForms.ExclusiveOr(_forms, _written.Add); break;
            case ENodeOp.Not: ArithmeticForms.Complement(_forms, _written.Add); break;
            case ENodeOp.Shl: Shift(CilOpCodes.Shl); break;

            // The right shift is unsigned because the machine's shift is logical.
            case ENodeOp.Shr: Shift(CilOpCodes.Shr_Un); break;

            case ENodeOp.Truncate: Narrow(node.Aux); break;

            // Signed division narrows its operands first because the result depends on the width. An unsigned value
            // reads the same at 64 bits.
            case ENodeOp.Div: Divide(node.Aux, CilOpCodes.Div); break;
            case ENodeOp.Rem: Divide(node.Aux, CilOpCodes.Rem); break;
            case ENodeOp.DivUn: Plain(CilOpCodes.Div_Un); break;
            case ENodeOp.RemUn: Plain(CilOpCodes.Rem_Un); break;

            case ENodeOp.Cmp: Compare(node.Aux); break;

            case ENodeOp.SelectOnCompare or ENodeOp.Select: Select(); break;

            case ENodeOp.RaiseIf: RaiseWhenTrue(node.Aux); break;
            case ENodeOp.NullCheck: RaiseWhenZero(SynthesizedFault.NullReference); break;
            case ENodeOp.BoundsCheck: CheckBounds(node.Aux); break;
            case ENodeOp.CastCheck: CheckCast(node.Constant.AsI64(), node.Aux); break;

            // Only signed checked operations arrive as one node. The lowering builds the unsigned ones from a predicate
            // and a raise.
            case ENodeOp.AddOvf: Checked(node.Aux, CilOpCodes.Add_Ovf, CilOpCodes.Add); break;
            case ENodeOp.SubOvf: Checked(node.Aux, CilOpCodes.Sub_Ovf, CilOpCodes.Sub); break;
            case ENodeOp.MulOvf: Checked(node.Aux, CilOpCodes.Mul_Ovf, CilOpCodes.Mul); break;

            // Pins a computation into the chain and yields it unchanged.
            case ENodeOp.FaultingValue: break;

            case ENodeOp.Load when StoredCell(node) is { } read:
                _written.Add(new CilInstruction(CilOpCodes.Ldloc, _cells!(read, null)));
                break;

            case ENodeOp.Store when StoredCell(node) is { } wrote:
                var leaves = StackType(node.Children[1]);
                var cell = _cells!(wrote, leaves);
                ConvertOrNull(leaves, cell.VariableType);
                _written.Add(new CilInstruction(CilOpCodes.Stloc, cell));
                break;

            case ENodeOp.Load: LoadCell(node.Aux); break;
            case ENodeOp.Store: StoreCell(node.Aux); break;
            case ENodeOp.FrameAddr: FrameAddress(node.Aux); break;
            case ENodeOp.Syscall: CrossOut(node.Aux, node.Children.Length - 1); break;
            case ENodeOp.Call: CallInternal(node.Aux); break;

            case ENodeOp.Stored: Carry(node.Aux); break;

            default:
                throw new NotSupportedException(
                    $"An expression written as IL contains {node.Op} but this writer does not write it. Add it here or "
                    + "build the shape out of what is already written.");
        }
    }

    protected override CilLocalVariable Save(ENode node)
    {
        var local = Local(LocalType(node));

        // A native integer is widened before it is stored as a 64-bit value.
        if (IsWord(local.VariableType) && Widening(StackTypeOf(node)) is { } widened)
            _written.Add(new CilInstruction(widened));

        _written.Add(new CilInstruction(CilOpCodes.Stloc, local));
        _written.Add(new CilInstruction(CilOpCodes.Ldloc, local));

        return local;
    }

    protected override void Reuse(CilLocalVariable held)
    {
        _written.Add(new CilInstruction(CilOpCodes.Ldloc, held));
    }

    private void Carry(int index)
    {
        if (_carried is not { } table)
            throw new NotSupportedException(
                "An expression written as IL embeds an instruction whole but the writer was given no table of them. "
                + "Such a body is written with the table its lift filled.");

        var instruction = table.Instruction(index);
        _written.Add(new CilInstruction(instruction.OpCode, instruction.Operand));
    }

    private void Divide(int widthBits, CilOpCode code)
    {
        if (widthBits == 64)
        {
            Plain(code);
            return;
        }

        if (widthBits != 32)
            throw new NotSupportedException(
                $"An expression written as IL divides at {widthBits} bits and this value model does not divide at that "
                + "width.");

        var right = Local();
        _written.Add(new CilInstruction(CilOpCodes.Stloc, right));
        Plain(CilOpCodes.Conv_I4);
        _written.Add(new CilInstruction(CilOpCodes.Ldloc, right));
        Plain(CilOpCodes.Conv_I4);
        Plain(code);
        Plain(CilOpCodes.Conv_I8);
    }

    private void RaiseWhenTrue(int fault)
    {
        var past = new CilInstructionLabel();
        _written.Add(new CilInstruction(CilOpCodes.Brfalse, past));
        Raise(fault);
        past.Instruction = Nop();
    }

    private void RaiseWhenZero(SynthesizedFault fault)
    {
        var past = new CilInstructionLabel();
        Plain(CilOpCodes.Dup);
        _written.Add(new CilInstruction(CilOpCodes.Brtrue, past));
        Raise((int)fault);
        past.Instruction = Nop();
    }

    private void CheckBounds(int fault)
    {
        var length = Local();
        var past = new CilInstructionLabel();
        _written.Add(new CilInstruction(CilOpCodes.Stloc, length));
        Plain(CilOpCodes.Dup);
        _written.Add(new CilInstruction(CilOpCodes.Ldloc, length));
        _written.Add(new CilInstruction(CilOpCodes.Blt_Un, past));
        Raise(fault);
        past.Instruction = Nop();
    }

    private void CrossOut(int index, int count)
    {
        var memory = Addressed();
        var hostCalls = _hostCalls
                        ?? throw new NotSupportedException(
                            "An expression written as IL calls the host but this writer was given no boundary. A body "
                            + "that calls the host needs one.");

        var words = new CilLocalVariable[count];
        for (var word = count - 1; word >= 0; word--)
        {
            words[word] = Local();
            _written.Add(new CilInstruction(CilOpCodes.Stloc, words[word]));
        }

        var laid = Local(_module.CorLibTypeFactory.Int64.MakeSzArrayType());
        _written.Add(new CilInstruction(CilOpCodes.Ldc_I4, count));
        _written.Add(new CilInstruction(CilOpCodes.Newarr,
            _module.CorLibTypeFactory.Int64.ToTypeDefOrRef()));
        _written.Add(new CilInstruction(CilOpCodes.Stloc, laid));
        for (var word = 0; word < count; word++)
        {
            _written.Add(new CilInstruction(CilOpCodes.Ldloc, laid));
            _written.Add(new CilInstruction(CilOpCodes.Ldc_I4, word));
            _written.Add(new CilInstruction(CilOpCodes.Ldloc, words[word]));
            Plain(CilOpCodes.Stelem_I8);
        }

        Push(hostCalls.Boundary);
        _written.Add(new CilInstruction(CilOpCodes.Ldc_I4, index));
        _written.Add(new CilInstruction(CilOpCodes.Ldloc, laid));
        Push(memory.Band);
        Push(memory.Frame);
        Push(memory.Key);
        _written.Add(new CilInstruction(CilOpCodes.Call, hostCalls.Cross));
    }

    private void CallInternal(int index)
    {
        var calls = _calls
                    ?? throw new NotSupportedException(
                        "An expression written as IL calls its own program but this writer was given no callees. A "
                        + "call names an index in the method list of that compile's whole program and a writer without "
                        + "the list cannot know what it meant.");

        if (index < 0 || index >= calls.Callees.Count)
            throw new NotSupportedException(
                $"An expression written as IL calls method {index} but this writer was given {calls.Callees.Count}. "
                + "The callees are the whole program's in its own order.");

        _written.Add(new CilInstruction(CilOpCodes.Call, calls.Callees[index]));
    }

    private void CheckCast(long key, int keyOffset)
    {
        var memory = Addressed();
        var reference = Local();
        var past = new CilInstructionLabel();

        Plain(CilOpCodes.Dup);
        _written.Add(new CilInstruction(CilOpCodes.Stloc, reference));
        Plain(CilOpCodes.Dup);
        _written.Add(new CilInstruction(CilOpCodes.Ldc_I8, 0L));
        _written.Add(new CilInstruction(CilOpCodes.Ble, past));

        Push(memory.Band);
        Push(memory.Frame);
        Push(memory.Key);
        _written.Add(new CilInstruction(CilOpCodes.Ldloc, reference));
        Offset(keyOffset);
        _written.Add(new CilInstruction(CilOpCodes.Call, memory.Peek));
        _written.Add(new CilInstruction(CilOpCodes.Ldc_I8, key));
        _written.Add(new CilInstruction(CilOpCodes.Beq, past));

        Raise((int)SynthesizedFault.InvalidCast);
        past.Instruction = Nop();
    }

    private void Checked(int widthBits, CilOpCode checkedCode, CilOpCode plainCode)
    {
        if (widthBits == 64)
        {
            Plain(checkedCode);
            return;
        }

        if (widthBits != 32)
            throw new NotSupportedException(
                $"An expression written as IL checks {plainCode} at {widthBits} bits and this value model does not "
                + "check at that width.");

        var right = Local();
        _written.Add(new CilInstruction(CilOpCodes.Stloc, right));
        Plain(CilOpCodes.Conv_I4);
        _written.Add(new CilInstruction(CilOpCodes.Ldloc, right));
        Plain(CilOpCodes.Conv_I4);
        Plain(checkedCode);
        Plain(CilOpCodes.Conv_I8);
    }

    private void Raise(int fault)
    {
        var faults = _faults
                     ?? throw new NotSupportedException(
                         "An expression written as IL guards a computation but this writer was given no way to raise. "
                         + "A body that guards anything is given a way to raise.");

        _written.Add(new CilInstruction(CilOpCodes.Ldc_I4, fault));
        _written.Add(new CilInstruction(CilOpCodes.Call, faults.Raise));
    }

    private CilInstruction Nop()
    {
        var nop = new CilInstruction(CilOpCodes.Nop);
        _written.Add(nop);

        return nop;
    }

    private void LoadCell(int offset)
    {
        var memory = Addressed();
        var address = Local();
        Offset(offset);
        _written.Add(new CilInstruction(CilOpCodes.Stloc, address));

        Push(memory.Band);
        Push(memory.Frame);
        Push(memory.Key);
        _written.Add(new CilInstruction(CilOpCodes.Ldloc, address));
        _written.Add(new CilInstruction(CilOpCodes.Call, memory.Peek));
    }

    private void StoreCell(int offset)
    {
        var memory = Addressed();
        var value = Local();
        var address = Local();
        _written.Add(new CilInstruction(CilOpCodes.Stloc, value));
        Offset(offset);
        _written.Add(new CilInstruction(CilOpCodes.Stloc, address));

        Push(memory.Band);
        Push(memory.Frame);
        Push(memory.Key);
        _written.Add(new CilInstruction(CilOpCodes.Ldloc, address));
        _written.Add(new CilInstruction(CilOpCodes.Ldloc, value));
        _written.Add(new CilInstruction(CilOpCodes.Call, memory.Poke));
    }

    private void FrameAddress(int offset)
    {
        Push(Addressed().FramePointer);
        Offset(offset);
    }

    private void Offset(int offset)
    {
        if (offset == 0) return;

        _written.Add(new CilInstruction(CilOpCodes.Ldc_I8, (long)offset));
        Plain(CilOpCodes.Add);
    }

    private void Push(IReadOnlyList<CilInstruction> instructions)
    {
        foreach (var instruction in instructions)
            _written.Add(new CilInstruction(instruction.OpCode, instruction.Operand));
    }

    protected override IEnumerable<EClassId> Operands(ENode node)
    {
        if (StoredCell(node) is null) return base.Operands(node);

        return node.Op == ENodeOp.Load ? [] : [node.Children[1]];
    }

    /// <summary>Returns the cell a node writes and its type. The offset is -1 when it writes none.</summary>
    public (int Offset, TypeSignature? Carries) CellWritten(ENode node)
    {
        if (node.Op != ENodeOp.Store || StoredCell(node) is not { } offset) return (-1, null);

        return (offset, StackType(node.Children[1]));
    }

    private int? StoredCell(ENode node)
    {
        if (_cells is null) return null;
        if (node.Op is not (ENodeOp.Load or ENodeOp.Store)) return null;
        if (node.Aux != 0 || node.Children.Length == 0) return null;

        var addressed = NodeOf(node.Children[0]);
        return addressed.Op == ENodeOp.FrameAddr ? addressed.Aux : null;
    }

    protected override void AfterOperand(ENode parent, int index, EClassId child)
    {
        // Under the wrapper convention every slot is a 64-bit value and needs no conversion.
        if (_valueTypes is null) return;

        if (parent.Op == ENodeOp.Stored)
        {
            // A passed through call needs its 64-bit arguments narrowed to the declared parameter types.
            if (Expected(parent, index) is not { } wants) return;

            ConvertTo(StackType(child), wants);

            return;
        }

        if (!ComputesInWords(parent.Op)) return;

        // A shift amount counts bits and is converted to a 32-bit integer.
        if (parent.Op is ENodeOp.Shl or ENodeOp.Shr && index == 1)
        {
            if (IsWord(StackType(child))) _written.Add(new CilInstruction(CilOpCodes.Conv_I4));

            return;
        }

        if (Widening(StackType(child)) is not { } widened) return;

        _written.Add(new CilInstruction(widened));
    }

    private TypeSignature? Expected(ENode node, int index)
    {
        if (_carried is null) return null;

        var instruction = _carried.Instruction(node.Aux);

        // The opcode of an element access fixes the type of its index and of a stored element.
        if (index == 1 && Indexed(instruction.OpCode.Code)) return _module.CorLibTypeFactory.Int32;
        if (index == 2 && ElementWidth(instruction.OpCode.Code, load: false) is { } element)
            return element;

        if (Stored(instruction, index) is { } written) return written;

        if (instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt or CilCode.Newobj))
            return null;

        if (instruction.Operand is not IMethodDescriptor { Signature: { } signature }) return null;

        var receivers = signature.HasThis && instruction.OpCode.Code != CilCode.Newobj ? 1 : 0;
        var declared = index - receivers;

        return declared >= 0 && declared < signature.ParameterTypes.Count
            ? signature.ParameterTypes[declared]
            : null;
    }

    private TypeSignature? Stored(CilInstruction instruction, int index)
    {
        var factory = _module.CorLibTypeFactory;

        return instruction.OpCode.Code switch
        {
            CilCode.Stfld when index == 1 => FieldTypeOf(instruction),
            CilCode.Stsfld when index == 0 => FieldTypeOf(instruction),
            CilCode.Stobj when index == 1 && instruction.Operand is ITypeDefOrRef stated =>
                factory.FromType(stated),
            CilCode.Stind_I1 when index == 1 => factory.SByte,
            CilCode.Stind_I2 when index == 1 => factory.Int16,
            CilCode.Stind_I4 when index == 1 => factory.Int32,
            CilCode.Stind_I8 when index == 1 => factory.Int64,
            CilCode.Stind_I when index == 1 => factory.IntPtr,
            CilCode.Stind_R4 when index == 1 => factory.Single,
            CilCode.Stind_R8 when index == 1 => factory.Double,
            CilCode.Stind_Ref when index == 1 => factory.Object,
            _ => null
        };
    }

    private static TypeSignature? FieldTypeOf(CilInstruction instruction)
    {
        return instruction.Operand is IFieldDescriptor { Signature: { } field } ? field.FieldType : null;
    }

    private static bool ComputesInWords(ENodeOp op)
    {
        return op is not (ENodeOp.Stored or ENodeOp.Load or ENodeOp.Store or ENodeOp.Syscall
            or ENodeOp.Call or ENodeOp.FrameAddr);
    }

    private TypeSignature? StackType(EClassId id)
    {
        // A class in a local has the local's type because a load pushes the type of the slot.
        return TryLocation(id, out var home) ? home.VariableType : StackTypeOf(NodeOf(id));
    }

    private TypeSignature? StackTypeOf(ENode node)
    {
        return node.Op switch
        {
            ENodeOp.Stored => _carried is null
                ? null
                : _carried.Instruction(node.Aux).OpCode.Code switch
                {
                    CilCode.Ldstr => _module.CorLibTypeFactory.String,
                    CilCode.Ldnull => _module.CorLibTypeFactory.Object,

                    // A length is pushed as a native integer whatever type the table records for its consumer.
                    CilCode.Ldlen when _valueTypes is not null => _module.CorLibTypeFactory.IntPtr,

                    // An element load pushes the width of its opcode. The table records 64 bits for every number.
                    _ when _valueTypes is not null
                           && ElementWidth(_carried.Instruction(node.Aux).OpCode.Code, load: true)
                               is { } loaded => loaded,

                    // The instruction names no type for a reference element and the array supplies it.
                    CilCode.Ldelem_Ref => Referenced(node),
                    CilCode.Box => _module.CorLibTypeFactory.Object,

                    CilCode.Ldelema or CilCode.Unbox when _valueTypes is not null => Pointed(node),
                    CilCode.Ldflda or CilCode.Ldsflda when _valueTypes is not null
                        && FieldTypeOf(_carried.Instruction(node.Aux)) is { } addressed =>
                        addressed.MakeByReferenceType(),

                    // Refused because the type is unknown and a 64-bit value would hide the reference from the
                    // collector.
                    CilCode.Ldind_Ref => throw new UnsupportedIlException(null,
                        "A reference read through a pointer returns a type nothing names. The collector would not see "
                        + "it in a local."),
                    _ => _carried.GetResult(node.Aux)
                },
            ENodeOp.Param => _valueTypes is not null && node.Aux >= 0 && node.Aux < _valueTypes.Count
                ? _valueTypes[node.Aux]
                : null,

            ENodeOp.SelectOnCompare or ENodeOp.Select => Joined(node),

            ENodeOp.Load when _cells is not null && StoredCell(node) is { } cell =>
                _cells(cell, null).VariableType,
            _ => null
        };
    }

    private static TypeSignature? Underlying(TypeSignature? named)
    {
        if (named?.ElementType != ElementType.ValueType) return named;

        return named.ToTypeDefOrRef() is TypeDefinition { IsEnum: true } enumeration
            ? enumeration.GetEnumUnderlyingType() ?? named
            : named;
    }

    private static bool Indexed(CilCode code)
    {
        return code is CilCode.Ldelema or CilCode.Ldelem or CilCode.Ldelem_I or CilCode.Ldelem_I1
            or CilCode.Ldelem_I2 or CilCode.Ldelem_I4 or CilCode.Ldelem_I8 or CilCode.Ldelem_R4
            or CilCode.Ldelem_R8 or CilCode.Ldelem_Ref or CilCode.Ldelem_U1 or CilCode.Ldelem_U2
            or CilCode.Ldelem_U4 or CilCode.Stelem or CilCode.Stelem_I or CilCode.Stelem_I1
            or CilCode.Stelem_I2 or CilCode.Stelem_I4 or CilCode.Stelem_I8 or CilCode.Stelem_R4
            or CilCode.Stelem_R8 or CilCode.Stelem_Ref;
    }

    private TypeSignature? ElementWidth(CilCode code, bool load)
    {
        var factory = _module.CorLibTypeFactory;

        if (load)
            return code switch
            {
                CilCode.Ldelem_I1 => factory.SByte,
                CilCode.Ldelem_U1 => factory.Byte,
                CilCode.Ldelem_I2 => factory.Int16,
                CilCode.Ldelem_U2 => factory.UInt16,
                CilCode.Ldelem_I4 => factory.Int32,
                CilCode.Ldelem_U4 => factory.UInt32,
                CilCode.Ldelem_I => factory.IntPtr,
                _ => null
            };

        return code switch
        {
            CilCode.Stelem_I1 => factory.SByte,
            CilCode.Stelem_I2 => factory.Int16,
            CilCode.Stelem_I4 => factory.Int32,
            CilCode.Stelem_I8 => factory.Int64,
            CilCode.Stelem_I => factory.IntPtr,
            _ => null
        };
    }

    private TypeSignature? Joined(ENode node)
    {
        if (_joining > JoinDepth) return null;

        _joining++;
        try
        {
            TypeSignature? agreed = null;
            foreach (var child in Operands(node))
            {
                if (StackType(child) is not { } held) continue;
                if (agreed is null) agreed = held;
                else if (!SignatureComparer.Default.Equals(agreed, held)) return null;
            }

            return agreed;
        }
        finally
        {
            _joining--;
        }
    }

    private TypeSignature Referenced(ENode node)
    {
        if (node.Children.Length > 0 && StackType(node.Children[0]) is SzArrayTypeSignature array)
            return array.BaseType;

        throw new UnsupportedIlException(null,
            "A reference read out of an array of unknown type cannot be passed on because the collector would not see "
            + "it in the local.");
    }

    private TypeSignature? Pointed(ENode node)
    {
        if (_carried?.Instruction(node.Aux).Operand is not ITypeDefOrRef named) return null;

        return _module.CorLibTypeFactory.FromType(named) is { } element
            ? element.MakeByReferenceType()
            : null;
    }

    private static bool IsWord(TypeSignature? held)
    {
        return held is null || held.ElementType is ElementType.I8 or ElementType.U8;
    }

    private static CilOpCode? Narrowing(TypeSignature? wanted)
    {
        return Underlying(wanted)?.ElementType switch
        {
            ElementType.I1 => CilOpCodes.Conv_I1,
            ElementType.U1 => CilOpCodes.Conv_U1,
            ElementType.I2 => CilOpCodes.Conv_I2,
            ElementType.U2 or ElementType.Char => CilOpCodes.Conv_U2,
            ElementType.I4 or ElementType.Boolean => CilOpCodes.Conv_I4,
            ElementType.U4 => CilOpCodes.Conv_U4,
            _ => null
        };
    }

    private static CilOpCode? Widening(TypeSignature? held)
    {
        return held?.ElementType switch
        {
            ElementType.I1 or ElementType.I2 or ElementType.I4 or ElementType.I => CilOpCodes.Conv_I8,
            ElementType.U1 or ElementType.U2 or ElementType.U4 or ElementType.Char
                or ElementType.Boolean or ElementType.U => CilOpCodes.Conv_U8,
            _ => null
        };
    }

    private void ConvertTo(TypeSignature? leaves, TypeSignature? wants)
    {
        if (IsWord(leaves) && Narrowing(wants) is { } narrowed)
            _written.Add(new CilInstruction(narrowed));
        else if (IsWord(wants) && Widening(leaves) is { } grown)
            _written.Add(new CilInstruction(grown));
    }

    private void ConvertOrNull(TypeSignature? leaves, TypeSignature holds)
    {
        if (holds.IsValueType || holds.ElementType == ElementType.Void || _written.Count == 0)
        {
            ConvertTo(leaves, holds);

            return;
        }

        if (_written[^1] is { OpCode.Code: CilCode.Ldc_I8, Operand: 0L } zero)
        {
            zero.ReplaceWith(CilOpCodes.Ldnull);

            return;
        }

        if (!LeavesWord(_written[^1])) return;

        throw new UnsupportedIlException(null,
            "A value passed between blocks is a reference but the expression written for it is a 64-bit value. Only a "
            + "literal zero can represent a reference as a 64-bit value.");
    }

    private MachineMemory Addressed()
    {
        return _memory
               ?? throw new NotSupportedException(
                   "An expression written as IL addresses memory but this writer was given none. A body that reads or "
                   + "writes a cell is given the machine's memory.");
    }

    private void Compare(int kind)
    {
        Plain(kind switch
        {
            CmpKind.Equal => CilOpCodes.Ceq,
            CmpKind.Less => CilOpCodes.Clt,
            CmpKind.Greater => CilOpCodes.Cgt,
            _ => throw new NotSupportedException(
                $"An expression written as IL compares in sense {kind} and this writer does not write it.")
        });

        Plain(CilOpCodes.Conv_U8);
    }

    private void Select()
    {
        var whenFalse = Local();
        var whenTrue = Local();
        _written.Add(new CilInstruction(CilOpCodes.Stloc, whenFalse));
        _written.Add(new CilInstruction(CilOpCodes.Stloc, whenTrue));

        // x | -x has its sign bit set for every value but zero and an arithmetic shift spreads that bit across the
        // word.
        Plain(CilOpCodes.Dup);
        Plain(CilOpCodes.Neg);
        Plain(CilOpCodes.Or);
        _written.Add(new CilInstruction(CilOpCodes.Ldc_I4, 63));
        Plain(CilOpCodes.Shr);

        _written.Add(new CilInstruction(CilOpCodes.Ldloc, whenTrue));
        _written.Add(new CilInstruction(CilOpCodes.Ldloc, whenFalse));
        Plain(CilOpCodes.Xor);
        Plain(CilOpCodes.And);
        _written.Add(new CilInstruction(CilOpCodes.Ldloc, whenFalse));
        Plain(CilOpCodes.Xor);
    }

    private CilLocalVariable Local()
    {
        return Local(_module.CorLibTypeFactory.UInt64);
    }

    private TypeSignature LocalType(ENode node)
    {
        var leaves = StackTypeOf(node);

        return leaves is null || leaves.ElementType is ElementType.I or ElementType.U
            ? _module.CorLibTypeFactory.UInt64
            : leaves;
    }

    private CilLocalVariable Local(TypeSignature type)
    {
        var local = new CilLocalVariable(type);
        _locals.Add(local);

        return local;
    }

    private void Narrow(int aux)
    {
        var (width, signed) = TruncateAux.Unpack(aux);
        Plain((width, signed) switch
        {
            (8, true) => CilOpCodes.Conv_I1,
            (8, false) => CilOpCodes.Conv_U1,
            (16, true) => CilOpCodes.Conv_I2,
            (16, false) => CilOpCodes.Conv_U2,
            (32, true) => CilOpCodes.Conv_I4,
            (32, false) => CilOpCodes.Conv_U4,
            _ => throw new NotSupportedException(
                $"An expression written as IL narrows to {width} bits and this value model does not use that width.")
        });

        Plain(signed ? CilOpCodes.Conv_I8 : CilOpCodes.Conv_U8);
    }

    private void Shift(CilOpCode code)
    {
        Plain(CilOpCodes.Conv_I4);
        Plain(code);
    }

    private void Plain(CilOpCode code)
    {
        _written.Add(new CilInstruction(code));
    }
}
