using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Groups methods to give every target of a dynamic call the same convention.</summary>
internal static class ConventionPlanner
{
    public static ConventionPlan Plan(
        IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes,
        IReadOnlyDictionary<MethodDefinition, int> methodIndex,
        IReadOnlyList<MethodDefinition> bodies,
        Func<IMethodDescriptor, IMethodDescriptor> resolveGenericCallee)
    {
        var slots = CollectDispatchSlots(objectShapes, methodIndex);
        var classes = new ConventionMerge();

        foreach (var slot in slots.Values)
            classes.Merge(slot.Implementations);

        var addressTaken = CollectAddressTakenSignatures(bodies, methodIndex, slots, resolveGenericCallee);
        foreach (var members in addressTaken.Values)
            classes.Merge(members);

        foreach (var transfer in CollectTailTransfers(bodies, methodIndex, resolveGenericCallee))
            classes.Merge(transfer);

        var overrides = classes.NameEveryMember();

        var virtualCalls = new Dictionary<IMethodDescriptor, VirtualCallInfo>(ReferenceEqualityComparer.Instance);
        foreach (var (root, slot) in slots)
        {
            var info = new VirtualCallInfo
            {
                Slot = slot.Index,
                ConventionId = classes.NameOf(slot.Implementations[0]),
                ArgCount = root.Parameters.Count + (root.IsStatic ? 0 : 1)
            };

            virtualCalls[root] = info;
            foreach (var member in slot.Methods) virtualCalls[member] = info;
        }

        var indirect = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (key, members) in addressTaken)
            indirect[key] = classes.NameOf(members[0]);

        var constructedDelegates = CollectConstructedDelegates(bodies);

        return new ConventionPlan(overrides, virtualCalls, indirect)
        {
            ConstructedDelegates = constructedDelegates,
            DelegatesAsObjects = DelegatesAsObjects.Of(bodies, constructedDelegates),
            SharesDelegateCode = SharesDelegateCode(bodies),
            ReceivesHostDelegates = ReceivesHostDelegates(bodies)
        };
    }

    private static Dictionary<MethodDefinition, DispatchSlot> CollectDispatchSlots(
        IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes,
        IReadOnlyDictionary<MethodDefinition, int> methodIndex)
    {
        var byRoot = new Dictionary<MethodDefinition, DispatchSlot>(ReferenceEqualityComparer.Instance);

        foreach (var (type, shape) in objectShapes)
        {
            // No object has an interface as its type and the slots of default bodies are never used.
            if (!shape.Layout.IsPolymorphic || type.IsInterface) continue;

            foreach (var (root, implementation, at) in TypeShapeBuilder.DispatchSlots(type))
            {
                if (implementation.IsAbstract || !methodIndex.TryGetValue(implementation, out var index)) continue;

                if (!byRoot.TryGetValue(root, out var slot))
                {
                    slot = new DispatchSlot(at);
                    byRoot[root] = slot;
                }
                else if (slot.Index != at)
                {
                    throw new InvalidOperationException(
                        $"'{type.FullName}' fills '{root.FullName}' at dispatch index {at} and another type fills it "
                        + $"at {slot.Index}. A call through it would read two places.");
                }

                slot.Add(index, implementation);
            }
        }

        foreach (var root in byRoot.Where(pair => pair.Value.Implementations.Count == 0).Select(p => p.Key)
                     .ToList())
            byRoot.Remove(root);

        return byRoot;
    }

    private static Dictionary<string, List<int>> CollectAddressTakenSignatures(
        IReadOnlyList<MethodDefinition> bodies,
        IReadOnlyDictionary<MethodDefinition, int> methodIndex,
        IReadOnlyDictionary<MethodDefinition, DispatchSlot> slots,
        Func<IMethodDescriptor, IMethodDescriptor> resolveGenericCallee)
    {
        var byKey = new Dictionary<string, List<int>>(StringComparer.Ordinal);

        foreach (var body in bodies)
        {
            if (body.CilMethodBody is not { } code) continue;

            foreach (var instruction in code.Instructions)
            {
                if (instruction.OpCode.Code is not (CilCode.Ldftn or CilCode.Ldvirtftn)) continue;
                if (instruction.Operand is not IMethodDescriptor operand) continue;

                var target = resolveGenericCallee(operand);
                if (target.Signature is not { } signature) continue;
                if (CallSignatureKey.For(signature) is not { } key) continue;

                var reachable = instruction.OpCode.Code == CilCode.Ldvirtftn
                    ? DispatchableIndices(target, slots)
                    : DirectIndex(target, methodIndex);
                if (reachable.Count == 0) continue;

                if (!byKey.TryGetValue(key, out var members))
                {
                    members = [];
                    byKey[key] = members;
                }

                members.AddRange(reachable);
            }
        }

        return byKey;
    }

    /// <summary>Returns the names and variance keys of the delegate types the bodies construct.</summary>
    internal static HashSet<string> CollectConstructedDelegates(IReadOnlyList<MethodDefinition> bodies)
    {
        var constructed = new HashSet<string>(StringComparer.Ordinal);

        foreach (var body in bodies)
        {
            if (body.CilMethodBody is not { } code) continue;

            foreach (var instruction in code.Instructions)
            {
                if (instruction.OpCode.Code != CilCode.Newobj) continue;
                if (instruction.Operand is not IMethodDescriptor ctor) continue;
                if (!DelegateShape.IsDelegateConstructor(ctor)) continue;
                if (DelegateShape.ConstructedName(ctor) is { } name) constructed.Add(name);

                // A delegate of this type may be invoked through another instantiation variance converts it to.
                if (DelegateShape.VarianceKey(ctor.DeclaringType) is { } key) constructed.Add(key);
            }
        }

        return constructed;
    }

    private static bool SharesDelegateCode(IReadOnlyList<MethodDefinition> bodies)
    {
        var wrappers = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var body in bodies)
        {
            if (body.CilMethodBody is not { } code) continue;

            var instructions = code.Instructions;
            for (var at = 1; at < instructions.Count; at++)
            {
                if (instructions[at] is not { OpCode.Code: CilCode.Newobj, Operand: IMethodDescriptor ctor }) continue;
                if (!DelegateShape.IsDelegateConstructor(ctor)) continue;
                if (instructions[at - 1] is not { OpCode.Code: CilCode.Ldftn or CilCode.Ldvirtftn, Operand: IMethodDescriptor wrapped }) continue;
                if (DelegateShape.ConstructedName(ctor) is not { } type) continue;

                var method = wrapped.FullName;
                if (wrappers.TryGetValue(method, out var first) && first != type) return true;

                wrappers[method] = type;
            }
        }

        return false;
    }

    internal static bool ReceivesHostDelegates(IReadOnlyList<MethodDefinition> bodies)
    {
        Dictionary<string, bool> seen = new(StringComparer.Ordinal);

        foreach (var body in bodies)
        {
            if (body.CilMethodBody is not { } code) continue;

            foreach (var instruction in code.Instructions)
            {
                if (instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)) continue;
                if (instruction.Operand is not IMethodDescriptor { Signature: { } signature } called) continue;
                if (HostDelegatesRewrite.IsHostDelegateEntry(called)) return true;
                if (called is MethodDefinition || OwnDefinitions.FindMethod(called) is not null) continue;
                if (called.DeclaringType is { } owner
                    && (owner.IsTypeOf("System.Threading", "Interlocked")
                        || owner.IsTypeOf("System.Threading", "Volatile")))
                    continue;

                var returned = signature.ReturnType.InstantiateGenericTypes(
                    AsmResolver.DotNet.Signatures.GenericContext.FromMethod(called));
                if (returned.FullName is not { } name) continue;
                if (!seen.TryGetValue(name, out var delegates))
                {
                    delegates = PassedDelegates.IsDelegate(returned)
                                || (FrameworkTypes.IsDelegateBase(returned)
                                    && called.Name?.ToString() is not ("Combine" or "Remove" or "RemoveAll"
                                        or "CombineImpl" or "RemoveImpl"));
                    seen[name] = delegates;
                }

                if (delegates) return true;
            }
        }

        return false;
    }

    private static List<List<int>> CollectTailTransfers(
        IReadOnlyList<MethodDefinition> bodies,
        IReadOnlyDictionary<MethodDefinition, int> methodIndex,
        Func<IMethodDescriptor, IMethodDescriptor> resolveGenericCallee)
    {
        var transfers = new List<List<int>>();

        foreach (var body in bodies)
        {
            if (body.CilMethodBody is not { } code) continue;
            if (!methodIndex.TryGetValue(body, out var from)) continue;

            foreach (var instruction in code.Instructions)
            {
                if (instruction.OpCode.Code != CilCode.Jmp) continue;
                if (instruction.Operand is not IMethodDescriptor operand) continue;

                var targets = DirectIndex(resolveGenericCallee(operand), methodIndex);
                if (targets.Count == 0) continue;

                transfers.Add([from, .. targets]);
            }
        }

        return transfers;
    }

    private static List<int> DirectIndex(
        IMethodDescriptor target, IReadOnlyDictionary<MethodDefinition, int> methodIndex)
    {
        return target is MethodDefinition definition && methodIndex.TryGetValue(definition, out var index)
            ? [index]
            : [];
    }

    private static List<int> DispatchableIndices(
        IMethodDescriptor target, IReadOnlyDictionary<MethodDefinition, DispatchSlot> slots)
    {
        if (target is not MethodDefinition definition) return [];
        if (slots.TryGetValue(definition, out var byRoot)) return [.. byRoot.Implementations];

        foreach (var slot in slots.Values)
            if (slot.Fills(definition))
                return [.. slot.Implementations];

        return [];
    }
}
