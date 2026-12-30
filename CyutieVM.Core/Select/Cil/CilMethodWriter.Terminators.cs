using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Select.Lowering;
using CyutieVM.Core.Select.Lowering.Terminators;
using CyutieVM.Core.Select.Phi;

namespace CyutieVM.Core.Select.Cil;

internal sealed partial class CilMethodWriter
{
    private void EmitTerminator(
        Block block,
        BlockCode bc,
        IReadOnlyDictionary<EClassId, ENode> choices,
        CilWriter expressions)
    {
        switch (bc.Terminator)
        {
            case BlockTerminator.Transfers:
                throw new UnsupportedIlException(null,
                    $"The untyped IL writer does not yet write the frame transfer of block IL_{block.Offset:X4}.");

            case BlockTerminator.Rethrows or BlockTerminator.Raises:
                EmitRaise(block, bc, expressions);
                return;

            case BlockTerminator.Returns:
                EmitReturn(bc, expressions);
                return;

            // A switch with unreadable targets falls out of this case and is read again below.
            case BlockTerminator.Switches(var computed)
                when _terminators.ReadSwitchTargets(block) is { } targets:
                WriteExpression(expressions, bc, computed);
                var held = _locals.Fresh();
                StoreInto(held, expressions.ResultType);
                EmitSwitch(block, held, targets.CaseTargets, targets.DefaultTarget);
                return;
        }

        var successors = block.Successors;
        if (successors.Count == 1)
        {
            EmitEdge(block, successors[0]);
            return;
        }

        var conditional = successors.Count == 2 ? _terminators.ReadConditional(block, bc, choices) : null;
        if (conditional is not null)
        {
            EmitConditional(block, bc, conditional, expressions);
            return;
        }

        var switched = _terminators.ReadSwitch(block, bc, _ => true);
        if (switched is not null)
        {
            EmitSwitch(block, switched);
            return;
        }

        throw new UnsupportedIlException(null,
            $"Block IL_{block.Offset:X4} has {successors.Count} successors and no terminator this writer "
            + "recognizes.");
    }

    private void EmitRaise(Block block, BlockCode bc, CilWriter expressions)
    {
        if (bc.Rethrows)
            throw new UnsupportedIlException(null,
                $"Block IL_{block.Offset:X4} rethrows. That is legal only inside a handler and this writer places "
                + "none.");

        if (bc.RaiseValue is not { } raised)
            throw new UnsupportedIlException(null,
                $"Block IL_{block.Offset:X4} raises no value it computed and has no object to throw.");

        WriteExpression(expressions, bc, raised);
        Add(new CilInstruction(CilOpCodes.Throw));
    }

    private void EmitReturn(BlockCode bc, CilWriter expressions)
    {
        if (ReturnsValue() && bc.ReturnValue is { } returned)
        {
            WriteExpression(expressions, bc, returned);
            if (Narrowing(GetReturnType()) is { } narrowed)
                Add(new CilInstruction(narrowed));
            else if (Widening(GetReturnType(), expressions.ResultType) is { } widened)
                Add(new CilInstruction(widened));
        }

        Add(new CilInstruction(CilOpCodes.Ret));
    }

    private bool ReturnsValue()
    {
        return GetReturnType()?.ElementType != ElementType.Void;
    }

    private TypeSignature? GetReturnType()
    {
        var returned = _own?.Signature?.ReturnType;
        while (returned is CustomModifierTypeSignature modified) returned = modified.BaseType;

        return returned;
    }

    private void WriteWord(CilWriter expressions, BlockCode bc, EClassId root)
    {
        WriteExpression(expressions, bc, root);
        if (_own is not null && Widening(_module.CorLibTypeFactory.Int64, expressions.ResultType) is { } widened)
            Add(new CilInstruction(widened));
    }

    private static CilOpCode? Narrowing(TypeSignature? promised)
    {
        return promised?.ElementType switch
        {
            ElementType.I1 => CilOpCodes.Conv_I1,
            ElementType.U1 => CilOpCodes.Conv_U1,
            ElementType.I2 => CilOpCodes.Conv_I2,
            ElementType.U2 or ElementType.Char => CilOpCodes.Conv_U2,
            ElementType.I4 => CilOpCodes.Conv_I4,
            ElementType.U4 => CilOpCodes.Conv_U4,
            ElementType.Boolean => CilOpCodes.Conv_I4,
            _ => null
        };
    }

    private void EmitConditional(
        Block block,
        BlockCode bc,
        ConditionalTerminator conditional,
        CilWriter expressions)
    {
        var taken = new CilInstructionLabel();
        if (conditional.Compare is { } compare)
        {
            // Writes both sides as 64-bit values because either may come from a narrower slot.
            WriteWord(expressions, bc, compare.Left);
            var left = expressions.ResultType;
            WriteWord(expressions, bc, compare.Right);
            Comparable(block, left, expressions.ResultType);
            Add(new CilInstruction(BranchFor(compare.Sense), taken));
        }
        else
        {
            var condition = conditional.Condition
                            ?? throw new UnsupportedIlException(null,
                                $"Block IL_{block.Offset:X4} tests a value and names none.");

            // A branch on a value tests for nonzero at every width and for a reference.
            Add(new CilInstruction(CilOpCodes.Ldloc, _locals.Of(condition)));
            Add(new CilInstruction(CilOpCodes.Brtrue, taken));
        }

        // Each arm has its own label because its copies come before its jump.
        EmitEdge(block, conditional.WhenFalse);
        _pending = taken;
        EmitEdge(block, conditional.WhenTrue);
    }

    private void EmitSwitch(Block block, SwitchTerminator switched)
    {
        EmitSwitch(block, _locals.Of(switched.Index), switched.CaseTargets, switched.DefaultTarget);
    }

    private void EmitSwitch(
        Block block, CilLocalVariable index, IReadOnlyList<Block> caseTargets, Block defaultTarget)
    {
        var arms = new List<(CilInstructionLabel Arm, Block Target)>(caseTargets.Count);
        for (var position = 0; position < caseTargets.Count; position++)
        {
            var arm = new CilInstructionLabel();
            Add(new CilInstruction(CilOpCodes.Ldloc, index));
            if (Widening(_module.CorLibTypeFactory.Int64, index.VariableType) is { } widened)
                Add(new CilInstruction(widened));

            Add(new CilInstruction(CilOpCodes.Ldc_I8, (long)position));
            Add(new CilInstruction(CilOpCodes.Beq, arm));
            arms.Add((arm, caseTargets[position]));
        }

        EmitEdge(block, defaultTarget);

        foreach (var (arm, target) in arms)
        {
            _pending = arm;
            EmitEdge(block, target);
        }
    }

    private void EmitEdge(Block pred, Block succ)
    {
        var copies = PhiResolver.EdgeCopies(pred, succ, _ssa);
        if (copies.Count > 0)
        {
            var places = new List<(CilLocalVariable Dst, CilLocalVariable Src)>(copies.Count);
            // Source and destination are the same variable and this copy is the destination's only source of a type.
            foreach (var copy in copies)
            {
                var from = _locals.Of(copy.Src);
                places.Add((_locals.Of(copy.Dst, from.VariableType), from));
            }

            ParallelCopies.Emit(places, new EdgeCopySink(this));
        }

        Add(new CilInstruction(CilOpCodes.Br, LabelOf(succ)));
    }

    private void EmitCopy(CilLocalVariable dst, CilLocalVariable src)
    {
        Add(new CilInstruction(CilOpCodes.Ldloc, src));
        StoreInto(dst, src.VariableType);
    }

    private static void Comparable(Block block, TypeSignature? left, TypeSignature? right)
    {
        if (IsReferenceReturn(left) == IsReferenceReturn(right)) return;

        throw new UnsupportedIlException(null,
            $"Block IL_{block.Offset:X4} compares a reference against a word and this writer has no null to write in "
            + "the word's place.");
    }

    private static bool IsReferenceReturn(TypeSignature? returned)
    {
        return returned is { IsValueType: false } && returned.ElementType != ElementType.Void;
    }

    private static CilOpCode BranchFor(BranchSense sense)
    {
        return sense switch
        {
            BranchSense.Equal => CilOpCodes.Beq,
            BranchSense.NotEqual => CilOpCodes.Bne_Un,
            BranchSense.Less => CilOpCodes.Blt,
            BranchSense.LessOrEqual => CilOpCodes.Ble,
            BranchSense.Greater => CilOpCodes.Bgt,
            BranchSense.GreaterOrEqual => CilOpCodes.Bge,
            _ => throw new UnsupportedIlException(null,
                $"A branch taken on {BranchSenses.NameOf(sense)} is not one the untyped IL writer "
                + "writes.")
        };
    }

    private sealed class EdgeCopySink : ICopySink<CilLocalVariable>
    {
        private readonly CilMethodWriter _owner;

        public EdgeCopySink(CilMethodWriter owner)
        {
            _owner = owner;
        }

        public void Copy(CilLocalVariable dst, CilLocalVariable src)
        {
            _owner.EmitCopy(dst, src);
        }

        public CilLocalVariable Temp(int slot, CilLocalVariable like)
        {
            return _owner._locals.Temp(slot, like.VariableType);
        }

        public Exception Refusal(string message)
        {
            return new UnsupportedIlException(null, message);
        }
    }
}
