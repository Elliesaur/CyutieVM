using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;
using CyutieVM.Core.Vm.Syscalls;

namespace CyutieVM.Core.Select.Lowering;

// The value that reaches a faulting instruction has to be pinned before the handler runs.
internal sealed partial class LiftCore
{
    internal EClassId EmitExceptionObject()
    {
        var read = Graph.Add(new ENode(ENodeOp.ExceptionObject, [Effect]));
        Effect = read;
        return read;
    }

    internal EClassId EmitRaiseMaskOf(EClassId reference)
    {
        var held = EmitIsHostObject(reference);
        var nullRef = EmitConst(Value.Ref(Boundary.NullHandle));
        var instance = Graph.Add(new ENode(ENodeOp.Select, [held, nullRef, reference]));
        var own = EmitLoadInd(instance, Geometry.RaiseMaskPlace);

        var fault = Graph.Add(new ENode(ENodeOp.Syscall,
            [EmitConst(Value.I64(SynthesizedExceptionFactory.RaiseMaskOf)), reference, Effect],
            aux: Boundary.MakeException));
        Effect = fault;

        return Graph.Add(new ENode(ENodeOp.Select, [held, fault, own]));
    }

    /// <summary>Inserts a type test over the in-flight exception that returns the reference or null.</summary>
    internal EClassId EmitExceptionIsInst(long acceptedMask, EClassId reference)
    {
        var accepted = EmitExceptionAccepts(acceptedMask);
        var nullRef = EmitConst(Value.Ref(Boundary.NullHandle));
        return Graph.Add(new ENode(ENodeOp.Select, [accepted, reference, nullRef]));
    }

    internal EClassId EmitExceptionCast(long acceptedMask, EClassId reference)
    {
        if (!DisableChecks)
        {
            var accepted = EmitExceptionAccepts(acceptedMask);
            var rejected = Graph.Add(new ENode(ENodeOp.Sub, [EmitConst(Value.I64(1)), accepted]));
            Effect = Graph.Add(new ENode(ENodeOp.RaiseIf, [rejected, Effect],
                aux: (int)SynthesizedFault.InvalidCast));
        }

        return reference;
    }

    /// <summary>Picks one of two values by a flag that is exactly zero or one.</summary>
    internal EClassId EmitPick(EClassId flag, EClassId whenOne, EClassId whenZero)
    {
        return Graph.Add(new ENode(ENodeOp.Select, [flag, whenOne, whenZero]));
    }

    internal EClassId EmitKeyedAs(IReadOnlyList<int> typeIds, EClassId reference)
    {
        return EmitIsNonZero(EmitIsInst(typeIds, reference));
    }

    private EClassId EmitExceptionAccepts(long acceptedMask)
    {
        var key = Graph.Add(new ENode(ENodeOp.ExceptionKey, [Effect]));
        Effect = key;

        var intersection = Graph.Add(new ENode(ENodeOp.And, [key, EmitConst(Value.I64(acceptedMask))]));
        return EmitIsNonZero(intersection);
    }

    internal EClassId PinFaulting(EClassId value)
    {
        if (DisableChecks)
            return value;
        var pinned = Graph.Add(new ENode(ENodeOp.FaultingValue, [value, Effect]));
        Effect = pinned;
        return pinned;
    }
}
