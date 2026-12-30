using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Metadata.Extensions;
using Echo.DataFlow;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Spills every value left on the stack across a block boundary into locals.</summary>
internal static class StackSpill
{
    private enum Kind
    {
        Int,
        Long,
        Float,
        Reference,
        Value,
        Native,
        Address,
        Other
    }

    public static void ApplyToHandlers(ModuleDefinition module, bool valueTypes)
    {
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body || body.ExceptionHandlers.Count == 0) continue;

            body.Instructions.ExpandMacros();
            foreach (var handler in body.ExceptionHandlers.ToList())
                if (handler is
                    {
                        HandlerType: CilExceptionHandlerType.Exception or CilExceptionHandlerType.Finally
                            or CilExceptionHandlerType.Fault,
                        HandlerStart: CilInstructionLabel { Instruction: { } first },
                        HandlerEnd: CilInstructionLabel { Instruction: { } past }
                    })
                    Apply(module, body, first, past, handler.HandlerType == CilExceptionHandlerType.Exception, valueTypes);
        }
    }

    public static void ApplyToBodies(ModuleDefinition module)
    {
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body || body.Instructions.Count == 0) continue;

            body.Instructions.ExpandMacros();
            Carry(module, body, 0, body.Instructions.Count, false, true, true);
        }
    }

    public static void Apply(
        ModuleDefinition module,
        CilMethodBody body,
        CilInstruction first,
        CilInstruction past,
        bool holdsFault,
        bool valueTypes)
    {
        var il = body.Instructions;
        Carry(module, body, il.IndexOf(first), il.IndexOf(past), holdsFault, valueTypes, false);
    }

    private static void Carry(
        ModuleDefinition module,
        CilMethodBody body,
        int from,
        int to,
        bool holdsFault,
        bool valueTypes,
        bool wholeBody)
    {
        var il = body.Instructions;
        if (from < 0 || to <= from) return;

        if (Pops(body) is not { } pops) return;

        var run = il.Skip(from).Take(to - from).ToList();
        Dictionary<CilInstruction, int> index = new(ReferenceEqualityComparer.Instance);
        for (var at = 0; at < run.Count; at++)
            index[run[at]] = at;

        Dictionary<CilInstruction, List<Item>> arriving = new(ReferenceEqualityComparer.Instance);
        List<(CilInstruction Branch, CilInstruction Target)> carrying = [];
        List<(CilInstruction Branch, CilInstruction Target, Item[] Conditions)> conditional = [];
        HashSet<CilInstruction> falling = new(ReferenceEqualityComparer.Instance);
        List<Item>? stack = holdsFault ? [new Item(Kind.Reference, module.CorLibTypeFactory.Object)] : [];

        // The unwinder enters a nested handler. A catch or filter starts with the exception on the stack.
        Dictionary<CilInstruction, bool> entered = new(ReferenceEqualityComparer.Instance);
        foreach (var inner in body.ExceptionHandlers)
        {
            if (inner.HandlerStart is CilInstructionLabel { Instruction: { } entry } && index.ContainsKey(entry))
                entered[entry] = inner.HandlerType is CilExceptionHandlerType.Exception or CilExceptionHandlerType.Filter;

            if (inner.FilterStart is CilInstructionLabel { Instruction: { } filter } && index.ContainsKey(filter))
                entered[filter] = true;
        }

        foreach (var instruction in run)
        {
            if (arriving.TryGetValue(instruction, out var arrived))
            {
                if (stack is not null)
                {
                    if (stack.Count != arrived.Count) return;
                    if (stack.Count > 0) falling.Add(instruction);

                    for (var slot = 0; slot < stack.Count; slot++)
                        if (Joined(arrived[slot], stack[slot], module) is not { } joined) return;
                        else arrived[slot] = joined;
                }

                stack = [.. arrived];
            }
            else if (stack is null)
            {
                if (entered.TryGetValue(instruction, out var holdsTheFault))
                    stack = holdsTheFault ? [new Item(Kind.Reference, module.CorLibTypeFactory.Object)] : [];
                else if (!pops.ContainsKey(instruction))
                    continue;
                else if (wholeBody)
                    stack = [];
                else
                    return;
            }

            if (!pops.TryGetValue(instruction, out var popped)) return;

            var code = instruction.OpCode.Code;
            var conditions = instruction.IsConditionalBranch()
                             && instruction.Operand is ICilLabel
                ? popped
                : 0;
            var tested = stack!.Count >= conditions ? stack.Skip(stack.Count - conditions).ToArray() : [];

            if (!Step(instruction, popped, stack!, module, out var terminal)) return;

            if (instruction.Operand is CilInstructionLabel { Instruction: { } target } && code != CilCode.Leave)
            {
                if (!index.TryGetValue(target, out var targetAt)) return;

                if (targetAt <= index[instruction])
                {
                    if (!wholeBody || stack!.Count > 0) return;
                }
                else
                {
                    if (stack!.Count > 0 && conditions > 0) conditional.Add((instruction, target, tested));
                    else if (stack!.Count > 0 && code != CilCode.Br) return;

                    if (arriving.TryGetValue(target, out var known))
                    {
                        if (known.Count != stack!.Count) return;
                        for (var slot = 0; slot < known.Count; slot++)
                            if (Joined(known[slot], stack[slot], module) is not { } joined) return;
                            else known[slot] = joined;
                    }
                    else
                    {
                        arriving[target] = [.. stack!];
                    }

                    if (stack!.Count > 0 && conditions == 0) carrying.Add((instruction, target));
                }
            }
            else if (code == CilCode.Switch && instruction.Operand is IEnumerable<ICilLabel> targets)
            {
                if (stack!.Count > 0) return;

                foreach (var label in targets)
                {
                    if (label is not CilInstructionLabel { Instruction: { } entry }
                        || !index.TryGetValue(entry, out var entryAt))
                        return;

                    if (entryAt <= index[instruction])
                    {
                        if (!wholeBody) return;
                    }
                    else if (!arriving.TryAdd(entry, []) && arriving[entry].Count > 0)
                    {
                        return;
                    }
                }
            }
            else if (instruction.Operand is IEnumerable<ICilLabel> or ICilLabel && code != CilCode.Leave)
            {
                return;
            }

            if (code == CilCode.Leave && instruction.Operand is CilInstructionLabel { Instruction: { } exit }
                && index.TryGetValue(exit, out var exitAt) && exitAt > index[instruction])
                arriving.TryAdd(exit, []);

            if (terminal || code is CilCode.Br or CilCode.Leave) stack = null;
        }

        // The address of a local or argument is loaded again at each use. The lowering would not recognize it after a
        // round trip through a local.
        Dictionary<CilInstruction, SavedValue[]> carried = new(ReferenceEqualityComparer.Instance);
        foreach (var target in carrying.Select(one => one.Target).Concat(conditional.Select(one => one.Target)))
            if (!carried.ContainsKey(target))
            {
                var items = arriving[target];
                if (items.Any(one => one.Kind == Kind.Other || (one.Kind == Kind.Value && !valueTypes))) return;

                carried[target] =
                [
                    .. items.Select(item => new SavedValue(
                        item.Slot is null ? new CilLocalVariable(Typed(item, module)) : null, item.Slot))
                ];
            }

        foreach (var (target, slots) in carried)
            foreach (var slot in slots)
                if (slot.Local is { } local)
                    body.LocalVariables.Add(local);

        foreach (var (target, slots) in carried)
        {
            if (falling.Contains(target))
                for (var slot = slots.Length - 1; slot >= 0; slot--)
                    il.Insert(il.IndexOf(target), slots[slot].Store());

            var reloads = slots.Select(slot => slot.Load()).ToList();
            var at = il.IndexOf(target);
            for (var j = 0; j < reloads.Count; j++)
                il.Insert(at + j, reloads[j]);

            Repoint(body, target, reloads[0]);
        }

        foreach (var (branch, target) in carrying)
            for (var slot = carried[target].Length - 1; slot >= 0; slot--)
                il.Insert(il.IndexOf(branch), carried[target][slot].Store());

        foreach (var (branch, target, conditions) in conditional)
        {
            var held = conditions.Select(item => new CilLocalVariable(Typed(item, module))).ToArray();
            foreach (var slot in held)
                body.LocalVariables.Add(slot);

            var at = il.IndexOf(branch);
            List<CilInstruction> before = [];
            for (var k = held.Length - 1; k >= 0; k--)
                before.Add(new CilInstruction(CilOpCodes.Stloc, held[k]));

            for (var slot = carried[target].Length - 1; slot >= 0; slot--)
                before.Add(carried[target][slot].Store());

            foreach (var slot in held)
                before.Add(new CilInstruction(CilOpCodes.Ldloc, slot));

            for (var j = 0; j < before.Count; j++)
                il.Insert(at + j, before[j]);

            var after = at + before.Count + 1;
            foreach (var slot in carried[target])
                il.Insert(after++, slot.Load());
        }
    }

    private static Dictionary<CilInstruction, int>? Pops(CilMethodBody body)
    {
        DataFlowGraph<CilInstruction> graph;
        try
        {
            body.Instructions.CalculateOffsets();
            graph = StackArchitecture.BuildGraph(body);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }

        Dictionary<CilInstruction, int> pops = new(ReferenceEqualityComparer.Instance);
        foreach (var node in graph.Nodes)
            if (!node.IsExternal && node.Instruction is { } instruction)
                pops[instruction] = node.StackDependencies.Count;

        return pops;
    }

    private static void Repoint(CilMethodBody body, CilInstruction from, CilInstruction to)
    {
        foreach (var instruction in body.Instructions)
            if (instruction.Operand is IEnumerable<ICilLabel> labels)
                foreach (var label in labels)
                    Repoint(label, from, to);
            else
                Repoint(instruction.Operand as ICilLabel, from, to);

        foreach (var handler in body.ExceptionHandlers)
        {
            Repoint(handler.TryStart, from, to);
            Repoint(handler.TryEnd, from, to);
            Repoint(handler.HandlerStart, from, to);
            Repoint(handler.HandlerEnd, from, to);
            Repoint(handler.FilterStart, from, to);
        }
    }

    private static void Repoint(ICilLabel? label, CilInstruction from, CilInstruction to)
    {
        if (label is CilInstructionLabel named && ReferenceEquals(named.Instruction, from))
            named.Instruction = to;
    }

    private static TypeSignature Typed(Item item, ModuleDefinition module)
    {
        var factory = module.CorLibTypeFactory;

        return item.Kind switch
        {
            Kind.Int => factory.Int32,
            Kind.Long => factory.Int64,
            Kind.Float => factory.Double,
            Kind.Value => item.Type ?? factory.Object,
            Kind.Native => item.Type ?? factory.IntPtr,
            _ => item.Type ?? factory.Object
        };
    }

    private static Item? Joined(Item one, Item other, ModuleDefinition module)
    {
        if (one.Kind != other.Kind || one.Kind == Kind.Other) return null;
        if (one.Kind is Kind.Value or Kind.Native or Kind.Address)
            return !SignatureComparer.Default.Equals(one.Type, other.Type) ? null
                : ReferenceEquals(one.Slot, other.Slot) ? one
                : new Item(one.Kind, one.Type);

        if (one.Kind != Kind.Reference) return one;

        var type = one.Type is null ? other.Type
            : other.Type is null ? one.Type
            : SignatureComparer.Default.Equals(one.Type, other.Type) ? one.Type
            : module.CorLibTypeFactory.Object;

        return new Item(Kind.Reference, type);
    }

    private static Item Of(TypeSignature? type)
    {
        switch (type)
        {
            case CorLibTypeSignature corlib:
                return corlib.ElementType switch
                {
                    ElementType.Boolean or ElementType.Char or ElementType.I1 or ElementType.U1 or ElementType.I2
                        or ElementType.U2 or ElementType.I4 or ElementType.U4 => new Item(Kind.Int, null),
                    ElementType.I8 or ElementType.U8 => new Item(Kind.Long, null),
                    ElementType.R4 or ElementType.R8 => new Item(Kind.Float, null),
                    ElementType.String or ElementType.Object => new Item(Kind.Reference, type),
                    ElementType.I or ElementType.U => new Item(Kind.Native, type),
                    _ => new Item(Kind.Other, null)
                };
            case SzArrayTypeSignature or ArrayTypeSignature:
                return new Item(Kind.Reference, type);
            case GenericInstanceTypeSignature generic:
                return generic.IsValueType ? new Item(Kind.Value, type) : new Item(Kind.Reference, type);
            case TypeDefOrRefSignature { Type: TypeDefinition { IsEnum: true } }:
                return new Item(Kind.Int, null);
            case TypeDefOrRefSignature named:
                return named.IsValueType ? new Item(Kind.Value, type) : new Item(Kind.Reference, type);
            case ByReferenceTypeSignature:
                return new Item(Kind.Address, type);
            default:
                return new Item(Kind.Other, null);
        }
    }

    private static Item OfType(ITypeDefOrRef type)
    {
        return Of(SignatureOf(type));
    }

    // A cast or type test leaves a reference. That reference is a boxed value where the type is a value type.
    private static Item Cast(ITypeDefOrRef target, ModuleDefinition module)
    {
        var item = OfType(target);

        return item.Kind == Kind.Reference ? item : new Item(Kind.Reference, module.CorLibTypeFactory.Object);
    }

    // A type that does not resolve is read as a class.
    private static TypeSignature SignatureOf(ITypeDefOrRef type)
    {
        return type.ToResolvedSignature() ?? type.ToTypeSignature(false);
    }

    private static Item Arithmetic(CilCode code, Item left, Item right, ModuleDefinition module)
    {
        if (left.Kind is Kind.Native or Kind.Address || right.Kind is Kind.Native or Kind.Address)
            return Addressed(code, left, right, module);

        if (left.Kind == Kind.Float || right.Kind == Kind.Float) return new Item(Kind.Float, null);
        if (left.Kind == Kind.Long || right.Kind == Kind.Long) return new Item(Kind.Long, null);

        return left.Kind == Kind.Int && right.Kind == Kind.Int ? left : new Item(Kind.Other, null);
    }

    private static Item Addressed(CilCode code, Item left, Item right, ModuleDefinition module)
    {
        var plain = new Item(Kind.Native, module.CorLibTypeFactory.IntPtr);
        var moves = code is CilCode.Add or CilCode.Sub or CilCode.Add_Ovf or CilCode.Add_Ovf_Un or CilCode.Sub_Ovf
            or CilCode.Sub_Ovf_Un;
        var subtracts = code is CilCode.Sub or CilCode.Sub_Ovf or CilCode.Sub_Ovf_Un;

        if (left.Kind is not (Kind.Native or Kind.Address or Kind.Int)
            || right.Kind is not (Kind.Native or Kind.Address or Kind.Int))
            return new Item(Kind.Other, null);

        var leftMoves = left.Kind == Kind.Address;
        var rightMoves = right.Kind == Kind.Address;

        if (!moves)
            return left.Kind == Kind.Native && left.Type is CorLibTypeSignature ? left : plain;

        if (leftMoves && rightMoves) return subtracts ? plain : new Item(Kind.Other, null);
        if (leftMoves) return left;
        if (rightMoves) return subtracts ? new Item(Kind.Other, null) : right;
        if (left.Kind == Kind.Native && right.Kind == Kind.Native)
            return SignatureComparer.Default.Equals(left.Type, right.Type) ? left : plain;

        return left.Kind == Kind.Native ? left : right;
    }

    private static Item AddressOf(TypeSignature? type, object? slot = null)
    {
        while (type is CustomModifierTypeSignature or PinnedTypeSignature)
            type = ((TypeSpecificationSignature) type).BaseType;

        return type is null or ByReferenceTypeSignature or PointerTypeSignature or CorLibTypeSignature { ElementType: ElementType.TypedByRef }
            ? new Item(Kind.Other, null)
            : new Item(Kind.Address, new ByReferenceTypeSignature(type), slot);
    }

    private static TypeSignature Instantiated(IFieldDescriptor member, FieldSignature field)
    {
        return member is MemberReference { Parent: TypeSpecification { Signature: GenericInstanceTypeSignature generic } }
            ? field.FieldType.InstantiateGenericTypes(GenericContext.FromType(generic))
            : field.FieldType;
    }

    private static bool Step(CilInstruction instruction, int popped, List<Item> stack, ModuleDefinition module, out bool terminal)
    {
        terminal = false;
        if (stack.Count < popped) return false;

        Item[] taken = [.. stack.Skip(stack.Count - popped)];
        stack.RemoveRange(stack.Count - popped, popped);

        if (instruction.IsLdarg() && instruction.Operand is Parameter parameter)
        {
            stack.Add(Of(parameter.ParameterType));

            return true;
        }

        if (instruction.IsLdloc() && instruction.Operand is CilLocalVariable local)
        {
            stack.Add(Of(local.VariableType));

            return true;
        }

        if (instruction.IsLdcI4())
        {
            stack.Add(new Item(Kind.Int, null));

            return true;
        }

        if (instruction.IsStloc() || instruction.IsStarg()) return true;

        switch (instruction.OpCode.Code)
        {
            case CilCode.Nop or CilCode.Pop or CilCode.Stsfld or CilCode.Stfld
                or CilCode.Stelem_I1 or CilCode.Stelem_I2 or CilCode.Stelem_I4 or CilCode.Stelem_I8
                or CilCode.Stelem_R4 or CilCode.Stelem_R8 or CilCode.Stelem_Ref or CilCode.Stelem or CilCode.Stind_I1
                or CilCode.Stind_I2 or CilCode.Stind_I4 or CilCode.Stind_I8 or CilCode.Stind_R4 or CilCode.Stind_R8
                or CilCode.Stind_Ref or CilCode.Initobj or CilCode.Stobj or CilCode.Constrained or CilCode.Volatile
                or CilCode.Readonly or CilCode.Unaligned
                or CilCode.Br or CilCode.Brtrue or CilCode.Brfalse or CilCode.Beq or CilCode.Bne_Un or CilCode.Bge
                or CilCode.Bge_Un or CilCode.Bgt or CilCode.Bgt_Un or CilCode.Ble or CilCode.Ble_Un or CilCode.Blt
                or CilCode.Blt_Un or CilCode.Switch:
                return true;
            case CilCode.Ldc_I8:
                stack.Add(new Item(Kind.Long, null));

                return true;
            case CilCode.Ldc_R4 or CilCode.Ldc_R8:
                stack.Add(new Item(Kind.Float, null));

                return true;
            case CilCode.Ldnull:
                stack.Add(new Item(Kind.Reference, null));

                return true;
            case CilCode.Ldstr:
                stack.Add(new Item(Kind.Reference, module.CorLibTypeFactory.String));

                return true;
            case CilCode.Dup:
                stack.Add(taken[0]);
                stack.Add(taken[0]);

                return true;
            case CilCode.Ldfld when instruction.Operand is IFieldDescriptor { Signature: { } field } member:
                stack.Add(Of(Instantiated(member, field)));

                return true;
            case CilCode.Ldsfld when instruction.Operand is IFieldDescriptor { Signature: { } staticField }:
                stack.Add(Of(staticField.FieldType));

                return true;
            case CilCode.Add or CilCode.Sub or CilCode.Mul or CilCode.Div or CilCode.Div_Un or CilCode.Rem
                or CilCode.Rem_Un or CilCode.And or CilCode.Or or CilCode.Xor or CilCode.Add_Ovf
                or CilCode.Add_Ovf_Un or CilCode.Sub_Ovf or CilCode.Sub_Ovf_Un or CilCode.Mul_Ovf
                or CilCode.Mul_Ovf_Un:
                stack.Add(Arithmetic(instruction.OpCode.Code, taken[0], taken[1], module));

                return true;
            case CilCode.Shl or CilCode.Shr or CilCode.Shr_Un or CilCode.Neg or CilCode.Not:
                stack.Add(taken[0]);

                return true;
            case CilCode.Ceq or CilCode.Cgt or CilCode.Cgt_Un or CilCode.Clt or CilCode.Clt_Un
                or CilCode.Conv_I1 or CilCode.Conv_I2 or CilCode.Conv_I4 or CilCode.Conv_U1 or CilCode.Conv_U2
                or CilCode.Conv_U4 or CilCode.Ldlen or CilCode.Ldelem_I1 or CilCode.Ldelem_U1 or CilCode.Ldelem_I2
                or CilCode.Ldelem_U2 or CilCode.Ldelem_I4 or CilCode.Ldelem_U4:
                stack.Add(new Item(Kind.Int, null));

                return true;
            case CilCode.Conv_I8 or CilCode.Conv_U8 or CilCode.Ldelem_I8:
                stack.Add(new Item(Kind.Long, null));

                return true;
            case CilCode.Conv_R4 or CilCode.Conv_R8 or CilCode.Conv_R_Un or CilCode.Ldelem_R4 or CilCode.Ldelem_R8:
                stack.Add(new Item(Kind.Float, null));

                return true;
            case CilCode.Box:
                stack.Add(new Item(Kind.Reference, module.CorLibTypeFactory.Object));

                return true;
            case CilCode.Isinst or CilCode.Castclass when instruction.Operand is ITypeDefOrRef target:
                stack.Add(Cast(target, module));

                return true;
            case CilCode.Ldelem_Ref or CilCode.Ldind_Ref:
                stack.Add(new Item(Kind.Reference, null));

                return true;
            case CilCode.Ldind_I1 or CilCode.Ldind_U1 or CilCode.Ldind_I2 or CilCode.Ldind_U2 or CilCode.Ldind_I4
                or CilCode.Ldind_U4:
                stack.Add(new Item(Kind.Int, null));

                return true;
            case CilCode.Ldind_I8:
                stack.Add(new Item(Kind.Long, null));

                return true;
            case CilCode.Ldind_R4 or CilCode.Ldind_R8:
                stack.Add(new Item(Kind.Float, null));

                return true;
            case CilCode.Newarr when instruction.Operand is ITypeDefOrRef element:
                stack.Add(new Item(Kind.Reference, new SzArrayTypeSignature(SignatureOf(element))));

                return true;
            case CilCode.Ldelem or CilCode.Unbox_Any when instruction.Operand is ITypeDefOrRef produced:
                stack.Add(OfType(produced));

                return true;
            case CilCode.Call or CilCode.Callvirt or CilCode.Newobj when instruction.Operand is IMethodDescriptor method:
                return Called(instruction, method, stack);
            case CilCode.Ldloca when instruction.Operand is CilLocalVariable slot:
                stack.Add(AddressOf(slot.VariableType, slot));

                return true;
            case CilCode.Ldarga when instruction.Operand is Parameter slot:
                stack.Add(AddressOf(slot.ParameterType, slot));

                return true;
            case CilCode.Ldflda or CilCode.Ldsflda when instruction.Operand is IFieldDescriptor { Signature: { } place } member:
                stack.Add(AddressOf(Instantiated(member, place)));

                return true;
            case CilCode.Ldelema when instruction.Operand is ITypeDefOrRef element:
                stack.Add(AddressOf(element.ToResolvedSignature()));

                return true;
            case CilCode.Conv_I or CilCode.Conv_Ovf_I or CilCode.Conv_Ovf_I_Un:
                stack.Add(new Item(Kind.Native, module.CorLibTypeFactory.IntPtr));

                return true;
            case CilCode.Conv_U or CilCode.Conv_Ovf_U or CilCode.Conv_Ovf_U_Un:
                stack.Add(new Item(Kind.Native, module.CorLibTypeFactory.UIntPtr));

                return true;
            case CilCode.Ldind_I or CilCode.Ldelem_I:
                stack.Add(new Item(Kind.Native, module.CorLibTypeFactory.IntPtr));

                return true;
            case CilCode.Ldobj when instruction.Operand is ITypeDefOrRef loaded:
                stack.Add(OfType(loaded));

                return true;
            case CilCode.Ret or CilCode.Throw or CilCode.Rethrow or CilCode.Endfinally or CilCode.Endfilter:
                terminal = true;

                return true;
            case CilCode.Leave:
                stack.Clear();
                terminal = true;

                return true;
            default:
                return Pushed(instruction.OpCode, stack);
        }
    }

    private static bool Pushed(CilOpCode code, List<Item> stack)
    {
        if (!CilFlow.IsSequential(code)) return false;

        switch (code.StackBehaviourPush)
        {
            case CilStackBehaviour.Push0:
                return true;
            case CilStackBehaviour.VarPush:
                return false;
            case CilStackBehaviour.Push1_Push1:
                stack.Add(new Item(Kind.Other, null));
                stack.Add(new Item(Kind.Other, null));

                return true;
            default:
                stack.Add(new Item(Kind.Other, null));

                return true;
        }
    }

    private static bool Called(CilInstruction instruction, IMethodDescriptor method, List<Item> stack)
    {
        if (method.Signature is not { } signature) return false;

        if (instruction.OpCode.Code == CilCode.Newobj)
        {
            if (method.DeclaringType is not ITypeDefOrRef declaring) return false;

            stack.Add(OfType(declaring));

            return true;
        }

        var returned = signature.ReturnType;
        if (method is MemberReference { Parent: TypeSpecification { Signature: GenericInstanceTypeSignature generic } })
            returned = returned.InstantiateGenericTypes(GenericContext.FromType(generic));
        else if (method is MethodSpecification { Signature: { } arguments })
            returned = returned.InstantiateGenericTypes(new GenericContext(null, arguments));

        if (!returned.IsVoid()) stack.Add(Of(returned));

        return true;
    }

    private sealed class Item
    {
        public Item(Kind kind, TypeSignature? type, object? slot = null)
        {
            Kind = kind;
            Type = type;
            Slot = slot;
        }

        public Kind Kind { get; }

        public TypeSignature? Type { get; }

        public object? Slot { get; }
    }

    private sealed class SavedValue
    {
        private readonly object? _slot;

        public SavedValue(CilLocalVariable? local, object? slot)
        {
            Local = local;
            _slot = slot;
        }

        public CilLocalVariable? Local { get; }

        public CilInstruction Store()
        {
            return Local is null ? new CilInstruction(CilOpCodes.Pop) : new CilInstruction(CilOpCodes.Stloc, Local);
        }

        public CilInstruction Load()
        {
            return _slot switch
            {
                CilLocalVariable local => new CilInstruction(CilOpCodes.Ldloca, local),
                Parameter parameter => new CilInstruction(CilOpCodes.Ldarga, parameter),
                _ => new CilInstruction(CilOpCodes.Ldloc, Local)
            };
        }
    }
}
