using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;

namespace CyutieVM.Core.Front.Arrays;

/// <summary>Determines whether an array a method passes somewhere may change after it is passed.</summary>
internal static class ArrayChanges
{
    /// <summary>Determines whether the produced array may be written after one use.</summary>
    public static bool MayChange(StackProducers stack, CilInstruction producer, CilInstruction passed)
    {
        var body = stack.Body;
        if (producer.IsLdloc())
            return SlotChanges(stack, passed, producer.GetLocalVariable(body.LocalVariables));
        if (producer.IsLdarg() && body.Owner is { } owner)
            return SlotChanges(stack, passed, producer.GetParameter(owner.Parameters));

        return producer.OpCode.Code switch
        {
            CilCode.Newarr => false,
            CilCode.Call or CilCode.Callvirt => producer.Operand is IMethodDescriptor { DeclaringType: TypeDefinition },
            _ => true
        };
    }

    private static bool SlotChanges(StackProducers stack, CilInstruction passed, object slot)
    {
        foreach (var instruction in stack.Body.Instructions)
        {
            if (SlotOf(stack.Body, instruction) is not { } named || !ReferenceEquals(named.Slot, slot)) continue;
            if (named.Addressed) return true;
            if (stack.Consumers(instruction) is not { } uses) return true;

            foreach (var use in uses)
                if (use.Instruction != passed && !IsRead(use.Instruction))
                    return true;
        }

        return false;
    }

    // A short form has no variable in its operand. It is looked up through the body.
    private static (object Slot, bool Addressed)? SlotOf(CilMethodBody body, CilInstruction instruction)
    {
        if (instruction.IsLdloc()) return (instruction.GetLocalVariable(body.LocalVariables), false);
        if (instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S)
            return (instruction.GetLocalVariable(body.LocalVariables), true);
        if (body.Owner is not { } owner) return null;
        if (instruction.IsLdarg()) return (instruction.GetParameter(owner.Parameters), false);
        if (instruction.OpCode.Code is CilCode.Ldarga or CilCode.Ldarga_S)
            return (instruction.GetParameter(owner.Parameters), true);

        return null;
    }

    private static bool IsRead(CilInstruction consumer)
    {
        return consumer.OpCode.Code switch
        {
            CilCode.Ldlen or CilCode.Ldelem or CilCode.Ldelem_I or CilCode.Ldelem_I1 or CilCode.Ldelem_I2
                or CilCode.Ldelem_I4 or CilCode.Ldelem_I8 or CilCode.Ldelem_R4 or CilCode.Ldelem_R8
                or CilCode.Ldelem_Ref or CilCode.Ldelem_U1 or CilCode.Ldelem_U2 or CilCode.Ldelem_U4 => true,
            CilCode.Call or CilCode.Callvirt => consumer.Operand is IMethodDescriptor { DeclaringType: { } owner }
                                                && (owner.IsTypeOf("System.Linq", "Enumerable")
                                                    || owner.IsTypeOf("System", "String")),
            _ => false
        };
    }
}
