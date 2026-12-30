using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Front.Cil;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Infers the type of each value of a method from its IL.</summary>
internal static class TypeFlow
{
    public static TypeFlowReading Of(
        MethodDefinition method,
        IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes,
        CallResultType resultOf,
        Func<FieldDefinition, int?>? fieldOf = null,
        StackOperands? operands = null)
    {
        if (method.CilMethodBody is not { } body)
            return new TypeFlowReading { Locals = new Dictionary<int, int>(), Stores = [] };

        var rule = new ConcreteTypeRule(method, objectShapes, resultOf, fieldOf);
        var instructions = body.Instructions;
        var reads = operands ?? StackOperands.Of(body);

        Dictionary<int, int> locals = [];
        HashSet<int> refused = [];
        List<TypeFlowStore> stores = [];
        Dictionary<CilInstruction, TypeFlowSlot> slots = new(ReferenceEqualityComparer.Instance);
        int? returns = null;
        var returned = false;
        var disagreed = false;

        foreach (var instruction in instructions)
        {
            // A local whose address is taken may have writes that this analysis does not see.
            if (instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S)
                refused.Add(instruction.GetLocalVariableIndex());

            if (instruction.OpCode.Code == CilCode.Dup) continue;

            var popped = PopSlots(reads, slots, instruction);

            if (FieldStoreOf(instruction, popped) is { } store) stores.Add(store);

            if (instruction.OpCode.Code == CilCode.Ret && method.Signature?.ReturnType is not null
                                                       && !IsVoid(method))
            {
                var slot = popped.Count > 0 ? popped[^1] : null;
                if (!returned)
                {
                    returns = slot?.TypeId;
                }
                else if (returns != slot?.TypeId)
                {
                    disagreed = true;
                }

                returned = true;
            }

            if (instruction.IsStloc())
            {
                var slotIndex = instruction.GetLocalVariableIndex();
                var stored = popped.Count > 0 ? popped[^1] : null;
                if (stored?.TypeId is not { } typeId
                    || (locals.TryGetValue(slotIndex, out var already) && already != typeId))
                {
                    refused.Add(slotIndex);
                    locals.Remove(slotIndex);
                }
                else
                {
                    locals[slotIndex] = typeId;
                }
            }

            slots[instruction] = new TypeFlowSlot(
                rule.ConcreteType(instruction, popped.Count > 0 ? popped[0].TypeId : null,
                    LocalFor(instruction, locals, refused)), instruction);
        }

        foreach (var slotIndex in refused) locals.Remove(slotIndex);

        return new TypeFlowReading
        {
            Locals = locals,
            Returns = disagreed ? null : returns,
            Stores = stores
        };
    }

    private static TypeFlowStore? FieldStoreOf(CilInstruction instruction, IReadOnlyList<TypeFlowSlot> popped)
    {
        if (instruction.Operand is not FieldDefinition field || !ConcreteTypeRule.IsTracked(field)) return null;

        switch (instruction.OpCode.Code)
        {
            case CilCode.Stfld when popped.Count > 0:
                var written = popped[^1];

                return written.IsNull ? null : new TypeFlowStore(field, written.TypeId);

            case CilCode.Ldflda:
                return new TypeFlowStore(field, null);

            default:
                return null;
        }
    }

    private static int? LocalFor(
        CilInstruction instruction, IReadOnlyDictionary<int, int> locals, IReadOnlySet<int> refused)
    {
        if (!instruction.IsLdloc()) return null;

        var slot = instruction.GetLocalVariableIndex();
        return !refused.Contains(slot) && locals.TryGetValue(slot, out var held) ? held : null;
    }

    private static bool IsVoid(MethodDefinition method)
    {
        return method.Signature?.ReturnType.IsTypeOf("System", "Void") == true;
    }

    private static List<TypeFlowSlot> PopSlots(
        StackOperands operands, IReadOnlyDictionary<CilInstruction, TypeFlowSlot> slots, CilInstruction instruction)
    {
        List<TypeFlowSlot> taken = [];
        foreach (var producer in operands.ProducersOf(instruction))
            taken.Add(producer is not null && slots.TryGetValue(producer, out var slot)
                ? slot
                : new TypeFlowSlot(null, null));

        return taken;
    }
}
