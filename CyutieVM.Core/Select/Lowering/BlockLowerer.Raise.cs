using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using Echo.Ast;

namespace CyutieVM.Core.Select.Lowering;

// Builds the dispatch mask from the type that the producing instruction states. A mask that is too wide compiles
// cleanly and picks the wrong handler.
internal sealed partial class BlockLowerer
{
    private void LowerRaise(InstructionExpression<CilInstruction> raise)
    {
        if (raise.Instruction.OpCode.Code == CilCode.Rethrow)
        {
            _raises = true;
            _rethrows = true;
            _raiseMask = null;
            return;
        }

        // A body that is not dissolved is written back as CIL and the CLR raises it without a mask.
        if (!Dissolving)
        {
            if (raise.Arguments.Count != 1
                || raise.Arguments[0] is not InstructionExpression<CilInstruction> carried)
                throw Unsupported(raise.Instruction,
                    "A throw with no single operand cannot be lowered because the object it raises is the operand of "
                    + "the instruction.");

            _raiseValue = Eval(carried).Id;
            _raises = true;
            _raiseMask = null;
            return;
        }

        if (_exceptionTypes is null)
            throw Unsupported(raise.Instruction,
                "This compile did not build the whole program's exception table that a throw needs.");

        if (raise.Arguments.Count != 1
            || raise.Arguments[0] is not InstructionExpression<CilInstruction> thrown)
            throw Unsupported(raise.Instruction,
                "A throw with no single operand cannot be given a raise mask because the object it raises is what the "
                + "instruction reads.");

        // A saved exception rethrown after an await comes from a slot typed object. The static type's mask is too
        // narrow and the mask that the object stores is read.
        if (RaisedTypeOf(thrown.Instruction) is not { } declaring)
        {
            var carried = Eval(thrown).Id;
            _raiseValue = carried;
            _raiseMaskValue = _core.Accepts.RaiseByObject
                ? null
                : _core.EmitRaiseMaskOf(carried);
            _raises = true;
            _raiseMask = null;

            return;
        }

        long mask;
        try
        {
            mask = _exceptionTypes.RaiseMaskFor(declaring);
        }
        catch (NotSupportedException ex)
        {
            throw Unsupported(raise.Instruction, ex.Message);
        }

        _raiseValue = Eval(thrown).Id;
        _raises = true;
        _raiseMask = mask;
        _raiseType = declaring.FullName;
    }

    private static ITypeDescriptor? RaisedTypeOf(CilInstruction producer)
    {
        if (producer.OpCode.Code == CilCode.Newobj)
            return (producer.Operand as IMethodDescriptor)?.DeclaringType;

        if (producer.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)) return null;
        if (producer.Operand is not IMethodDescriptor { Signature.ReturnType: { } returned }) return null;

        return returned is TypeDefOrRefSignature { Type: TypeDefinition { IsSealed: true } sealedType }
            ? sealedType
            : null;
    }
}
