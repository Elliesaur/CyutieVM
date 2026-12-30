using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Memory;
using CyutieVM.Core.Values;
using Echo.Ast;

namespace CyutieVM.Core.Select.Lowering;

// A boxed framework value is a handle to the host's box. The null handle is the default value.
internal sealed partial class BlockLowerer
{
    // A box is a copy of the host's box and later writes through the value do not change it. The null handle boxes the
    // default.
    private EClassId BoxHostValue(CilInstruction ins, EClassId held)
    {
        return BoxHostValue(ins, HostValueType(ins), held);
    }

    private EClassId BoxHostValue(CilInstruction ins, TypeSignature type, EClassId held)
    {
        _core.ReferenceKinds.Record(held, ReferenceKind.Handle);

        var copy = _core.EmitExternalCall(ResolveExternalCall(CopiesBox(), ins), [held]);
        var blank = _core.EmitExternalCall(ResolveExternalCall(DefaultOf(type), ins), []);
        var none = _core.EmitCompare(CmpKind.Equal, false, held, _core.EmitConst(Value.I64(0)));
        var boxed = _core.EmitSelect(none, blank, copy);
        _core.ReferenceKinds.Record(boxed, ReferenceKind.Handle);

        return boxed;
    }

    // An unbox.any T of a box T copies the box. The null handle is the default and copies to itself.
    private (EClassId Id, Width Width)? TryLowerHeldCopy(InstructionExpression<CilInstruction> e, CilInstruction ins)
    {
        if (ins.OpCode.Code != CilCode.Unbox_Any || !HostValueLocals.IsHostValue(ins.Operand)
                                                || FrameworkNullables.IsBoxed(HostValueType(ins)))
            return null;
        if (e.Arguments is not [InstructionExpression<CilInstruction>
            {
                Instruction: { OpCode.Code: CilCode.Box } box, Arguments: [var boxedValue]
            } boxing]
            || !SignatureComparer.Default.Equals(HostValueType(box), HostValueType(ins)))
            return null;

        MarkReceiverSeen(boxing);
        var (held, _) = Eval(boxedValue);
        held = _core.Decode(held);
        _core.ReferenceKinds.Record(held, ReferenceKind.Handle);

        var copy = _core.EmitExternalCall(ResolveExternalCall(CopiesBox(), ins), [held]);
        _core.ReferenceKinds.Record(copy, ReferenceKind.Handle);

        return (copy, Width.Int64);
    }

    private EClassId UnboxHostValue(CilInstruction ins, EClassId boxed)
    {
        var copy = _core.EmitExternalCall(ResolveExternalCall(CopiesBox(), ins), [TestedBox(ins, boxed)]);
        _core.ReferenceKinds.Record(copy, ReferenceKind.Handle);

        return copy;
    }

    // Unboxing for a member call gives an address inside the box and writes go through to it.
    private EClassId? BoxReceiver(Expression<CilInstruction> argExpr, CilInstruction ins)
    {
        if (argExpr is not InstructionExpression<CilInstruction>
            {
                Instruction: { OpCode.Code: CilCode.Unbox } unbox,
                Arguments: [var boxedExpr]
            }
            || !HostValueLocals.IsHostValue(unbox.Operand)
            || !HostValueLocals.IsOwnTypeReceiver(ins.Operand as IMethodDescriptor, HostValueType(unbox)))
            return null;

        MarkReceiverSeen(argExpr);
        var (boxed, _) = Eval(boxedExpr);
        var receiver = TestedBox(unbox, boxed);
        _core.NoteScalarReceiver(receiver, HostValueType(unbox).FullName);

        return receiver;
    }

    private EClassId TestedBox(CilInstruction ins, EClassId boxed)
    {
        if (!MetadataFacts.TryFrameworkTypeIndex(ins, _core.Externals, out var index, out var refusal))
            throw Unsupported(ins,
                $"An unbox to '{HostValueType(ins).FullName}' needs the host to test the box but "
                + (refusal ?? "the host cannot name the type") + ".");

        var tested = _core.EmitFrameworkCast(index, _core.NullChecked(boxed));
        _core.ReferenceKinds.Record(tested, ReferenceKind.Handle);

        return tested;
    }

    private static TypeSignature HostValueType(CilInstruction ins)
    {
        return ((ITypeDefOrRef)ins.Operand!).ToTypeSignature(true);
    }

    private IMethodDescriptor CopiesBox()
    {
        return _core.Module!.DefaultImporter.ImportMethod(
            typeof(RuntimeHelpers).GetMethod(nameof(RuntimeHelpers.GetObjectValue))!);
    }

    private IMethodDescriptor DefaultOf(TypeSignature type)
    {
        var creates = _core.Module!.DefaultImporter.ImportMethod(
            typeof(Activator).GetMethod(nameof(Activator.CreateInstance), Type.EmptyTypes)!);

        return ((IMethodDefOrRef)creates).MakeGenericInstanceMethod([type]);
    }
}
