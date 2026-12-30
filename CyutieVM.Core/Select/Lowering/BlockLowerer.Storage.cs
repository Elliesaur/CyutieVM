using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering;

internal sealed partial class BlockLowerer
{
    private (EClassId Id, Width Width) ReadUse(CilInstruction ins)
    {
        // This must come before the struct shapes because memory-backed slots are usually structs.
        if (!Dissolving && SlotOffset(ins.Operand) is not null)
            return (_core.EmitStored(ins, [], SlotType(ins.Operand)), UseWidth(ins));

        // A parameter would otherwise be read as a scalar of its first field.
        if (ins.Operand is CilLocalVariable structLocal && StructShapeOf(structLocal.VariableType) is { } localShape)
        {
            if (TryReadOneCellStruct(structLocal, localShape) is { } wholeLocal)
                return (wholeLocal, UseWidth(ins));

            throw Unsupported(ins,
                $"Reading the local of struct type '{structLocal.VariableType.FullName}' as a whole "
                + $"needs a single value for its {localShape.Size} cells.");
        }

        if (ins.Operand is Parameter structParam && StructShapeOf(structParam.ParameterType) is { } paramShape)
        {
            if (TryReadOneCellStruct(structParam, paramShape) is { } wholeParam)
                return (wholeParam, UseWidth(ins));

            throw Unsupported(ins,
                $"Reading the parameter of struct type '{structParam.ParameterType.FullName}' whole instead of as a "
                + $"scalarized field access needs a single value for its {paramShape.Size} cells.");
        }

        // An address-taken local is not in SSA. Read it from the frame cell that every write to it uses.
        if (SlotOffset(ins.Operand) is { } loadOffset)
            return (_core.EmitLoadInd(_core.FrameAddrNode(loadOffset), 0), UseWidth(ins));

        var value = _ssa.ReachingDefinition(ins)
                    ?? throw Unsupported(ins,
                        $"{ins.OpCode.Code} at IL_{ins.Offset:X4} has no SSA reaching definition and no "
                        + $"memory-lowered slot of its own.");
        return (Resolve(value), UseWidth(ins));
    }

    private bool IsScalarizedStructLocal(SsaVariable variable)
    {
        if (variable.IsParameter) return false;
        if (_method?.CilMethodBody?.LocalVariables is not { } locals) return false;
        if (variable.Index < 0 || variable.Index >= locals.Count) return false;

        return StructShapeOf(locals[variable.Index].VariableType) is not null;
    }

    private EClassId? TryReadOneCellStruct(object slot, StructShape shape)
    {
        if (shape is not { Size: 1, Fields: [{ Nested: null } only] }) return null;

        if (MemoryBackedPointer(slot) is { } pointer)
            return _core.EmitLoadInd(pointer, only.Offset);

        if (_structFields.TryGetValue((slot, only.Name), out var scalarized))
            return scalarized;

        return slot is Parameter parameter
            ? InitialParamFieldValue(parameter, shape, only.Name)
            : _core.EmitConst(Value.I64(0));
    }

    private bool TryBindOneCellStruct(object slot, StructShape shape, EClassId value)
    {
        if (shape is not { Size: 1, Fields: [{ Nested: null } only] }) return false;

        if (MemoryBackedPointer(slot) is { } pointer)
            _core.EmitStoreInd(pointer, value, only.Offset);
        else
            _structFields[(slot, only.Name)] = value;

        return true;
    }

    private bool HasNoStructValue(SsaValue value)
    {
        if (value.Kind != SsaDefKind.Assignment) return false;
        if (_current.ContainsKey(value.Variable)) return false;
        if (!IsScalarizedStructLocal(value.Variable)) return false;

        if (MemoryBackedLocal(value.Variable))
            return true;

        throw Unsupported(null,
            $"The struct local {value.Variable.Name} is written through its fields and read outside the block that "
            + "wrote it. This block model cannot hold it in a single value.");
    }

    private bool MemoryBackedLocal(SsaVariable variable)
    {
        if (variable.IsParameter) return false;
        if (_method?.CilMethodBody?.LocalVariables is not { } locals) return false;
        if (variable.Index < 0 || variable.Index >= locals.Count) return false;

        return SlotOffset(locals[variable.Index]) is not null;
    }

    private static TypeSignature? SlotType(object? slot)
    {
        return slot switch
        {
            CilLocalVariable local => local.VariableType,
            Parameter parameter => parameter.ParameterType,
            _ => null
        };
    }

    private int? SlotOffset(object? slot)
    {
        return slot is not null && _memoryBackedSlotOffsets is not null
                                && _memoryBackedSlotOffsets.TryGetValue(slot, out var offset)
            ? offset
            : null;
    }

    private (EClassId Id, Width Width)? BindDef(CilInstruction ins, EClassId value)
    {
        if (!Dissolving && SlotOffset(ins.Operand) is not null)
        {
            _core.EmitStored(ins, [value]);
            return null;
        }

        value = _core.KeptAs(MetadataFacts.SlotType(ins.Operand), value);

        if (ins.Operand is CilLocalVariable structLocal && StructShapeOf(structLocal.VariableType) is { } bindShape)
        {
            if (TryBindOneCellStruct(structLocal, bindShape, value))
                return null;

            throw Unsupported(ins,
                $"Binding the local of struct type '{structLocal.VariableType.FullName}' as a whole "
                + $"needs a single value for its {bindShape.Size} cells.");
        }

        if (ins.Operand is Parameter structParam && StructShapeOf(structParam.ParameterType) is { } bindParamShape)
        {
            if (TryBindOneCellStruct(structParam, bindParamShape, value))
                return null;

            throw Unsupported(ins,
                "Binding a whole struct parameter value that is more than one cell is not supported.");
        }

        if (SlotOffset(ins.Operand) is { } storeOffset)
        {
            _core.EmitStoreInd(_core.FrameAddrNode(storeOffset), value, 0);
            return null;
        }

        var variable = ins.Operand switch
        {
            CilLocalVariable local => new SsaVariable(false, local.Index),
            Parameter parameter => new SsaVariable(true, parameter.Index),
            _ => throw Unsupported(ins, "A local/parameter store with an unexpected operand is not supported.")
        };
        _current[variable] = value;

        // A later read in the block still means this version even after another store to the slot.
        if (_ssa.DefinedBy.TryGetValue(ins, out var defined))
            _versions[defined] = value;

        return null;
    }
}
