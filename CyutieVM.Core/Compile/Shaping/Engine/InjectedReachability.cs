using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Front.Metadata;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Removes the parts of the injected copy a written program cannot reach.</summary>
internal sealed class InjectedReachability : IProtectionStage
{
    private static bool IsRequired(MethodDefinition method)
    {
        return method.IsConstructor || method.Name == "Invoke";
    }

    public string Name => "reachability walk";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        return Prune(injected, shaping.Roots, shaping.RootTypes);
    }

    public static IReadOnlyList<TypeDefinition> Prune(
        IReadOnlyList<TypeDefinition> injected,
        IReadOnlyList<MethodDefinition> roots,
        IReadOnlyList<TypeDefinition> rootTypes)
    {
        var all = injected.SelfAndNested().ToList();
        var owned = new HashSet<TypeDefinition>(all, ReferenceEqualityComparer.Instance);

        var reachable = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
        var named = new HashSet<TypeDefinition>(ReferenceEqualityComparer.Instance);
        var work = new Queue<MethodDefinition>();

        void Mark(MethodDefinition? method)
        {
            if (method is null || !owned.Contains(method.DeclaringType!)) return;
            if (reachable.Add(method)) work.Enqueue(method);
        }

        void Name(TypeDefinition? type)
        {
            if (type is null || !owned.Contains(type) || !named.Add(type)) return;

            // A type only loads with its base, its interfaces and whatever it initializes itself with.
            Name(OwnDefinitions.FindType(type.BaseType));
            foreach (var contract in type.Interfaces)
                Name(OwnDefinitions.FindType(contract.Interface));
            foreach (var method in type.Methods)
                if (method.IsConstructor || method.IsRuntimeSpecialName)
                    Mark(method);
        }

        // An override runs only on a constructed type. The first walk treats every type as constructible and later
        // walks use the newobj targets reached. Narrowing only removes constructions and the loop therefore terminates.
        IReadOnlySet<TypeDefinition>? constructed = null;
        while (true)
        {
            var found = Walk(constructed);
            if (constructed is not null && found.SetEquals(constructed)) break;
            constructed = found;
        }

        reachable.Clear();
        named.Clear();
        work.Clear();
        Walk(constructed);

        HashSet<TypeDefinition> Walk(IReadOnlySet<TypeDefinition>? instantiable)
        {
            reachable.Clear();
            named.Clear();
            work.Clear();
            Run(instantiable);

            // The callers of a root are not walked. A root that is a constructor marks its type as constructed.
            var built = new HashSet<TypeDefinition>(ReferenceEqualityComparer.Instance);
            foreach (var root in roots)
                if (root is { IsConstructor: true, IsStatic: false })
                    built.Add(root.DeclaringType!);

            foreach (var method in reachable)
            {
                if (method.CilMethodBody is not { } body) continue;
                foreach (var instruction in body.Instructions)
                    if (instruction.OpCode.Code == CilCode.Newobj
                        && instruction.Operand is MethodDefinition { DeclaringType: { } built1 })
                        built.Add(built1);
            }

            return built;
        }

        void Run(IReadOnlySet<TypeDefinition>? instantiable)
        {
            foreach (var type in rootTypes) Name(type);
            foreach (var root in roots) Mark(root);

            while (work.Count > 0)
            {
                var method = work.Dequeue();
                Name(method.DeclaringType);
                NameSignature(method.Signature, Name);

                if (method.CilMethodBody is not { } body) continue;

                foreach (var local in body.LocalVariables)
                    Name(OwnDefinitions.FindType(local.VariableType));
                foreach (var handler in body.ExceptionHandlers)
                    Name(OwnDefinitions.FindType(handler.ExceptionType));

                foreach (var instruction in body.Instructions)
                    switch (instruction.Operand)
                    {
                        case MethodDefinition called:
                            Mark(called);
                            MarkOverrides(all, owned, called, Mark, instantiable);
                            break;
                        case MemberReference { IsMethod: true } reference:
                            Mark(OwnDefinitions.FindMethod(reference));
                            break;
                        case MethodSpecification { Method: { } generic }:
                            Mark(generic as MethodDefinition);
                            break;
                        case FieldDefinition field:
                            Name(field.DeclaringType);
                            Name(OwnDefinitions.FindType(field.Signature?.FieldType));
                            break;
                        case ITypeDefOrRef type:
                            Name(OwnDefinitions.FindType(type));
                            break;
                    }

                // A kept type keeps its dispatch surface and the types of its fields. Those can require more types and
                // the walk repeats until nothing changes.
                if (work.Count == 0)
                    foreach (var type in all.Where(named.Contains).ToArray())
                    {
                        foreach (var field in type.Fields)
                            Name(OwnDefinitions.FindType(field.Signature?.FieldType));
                        if (instantiable?.Contains(type) != false)
                            MarkDispatchTargets(type, Mark);
                    }
            }
        }

        foreach (var type in all)
        {
            if (!named.Contains(type)) continue;

            // The runtime requires the constructor and Invoke of a delegate although nothing in the copy calls them.
            // BeginInvoke and EndInvoke can be pruned.
            var keep = type.IsDelegate
                ? new Func<MethodDefinition, bool>(IsRequired)
                : reachable.Contains;

            foreach (var method in type.Methods.Where(m => !keep(m)).ToArray())
                type.Methods.Remove(method);

            foreach (var unbound in type.MethodImplementations.Where(bound => IsRemoved(bound.Body)).ToArray())
                type.MethodImplementations.Remove(unbound);
        }

        foreach (var type in all)
        {
            if (named.Contains(type)) continue;
            if (type.DeclaringType is { } parent)
                parent.NestedTypes.Remove(type);
            else
                type.DeclaringModule?.TopLevelTypes.Remove(type);
        }

        return [.. injected.Where(named.Contains)];
    }

    private static bool IsRemoved(IMethodDefOrRef? method)
    {
        return method is MethodDefinition { DeclaringType: null };
    }

    private static void MarkDispatchTargets(TypeDefinition type, Action<MethodDefinition?> reach)
    {
        foreach (var implementation in type.MethodImplementations)
            reach(implementation.Body as MethodDefinition);

        foreach (var method in type.Methods)
            if (method.IsVirtual && !method.IsNewSlot)
                reach(method);

        if (type.Interfaces.Count == 0) return;

        // Framework interfaces cannot be enumerated because this runtime must never resolve framework references.
        // Methods shaped like implicit implementations are kept to satisfy the contract.
        foreach (var contract in type.Interfaces)
        {
            if (OwnDefinitions.FindType(contract.Interface) is not null) continue;

            foreach (var method in type.Methods)
                if (method.IsVirtual && method.IsNewSlot && method.IsFinal)
                    reach(method);

            break;
        }

        var comparer = new SignatureComparer();
        foreach (var contract in type.Interfaces)
        {
            if (OwnDefinitions.FindType(contract.Interface) is not { } declared) continue;
            foreach (var required in declared.Methods)
            foreach (var candidate in type.Methods)
                if (candidate.Name == required.Name
                    && candidate.Signature is { } own
                    && required.Signature is { } wanted
                    && comparer.Equals(own, wanted))
                    reach(candidate);
        }
    }

    private static void MarkOverrides(
        IReadOnlyList<TypeDefinition> all,
        IReadOnlySet<TypeDefinition> owned,
        MethodDefinition called,
        Action<MethodDefinition?> reach,
        IReadOnlySet<TypeDefinition>? instantiable)
    {
        if (!called.IsVirtual || called.DeclaringType is not { } declaring || !owned.Contains(declaring)) return;

        var comparer = new SignatureComparer();
        foreach (var type in all)
        {
            if (instantiable?.Contains(type) == false) continue;
            foreach (var candidate in type.Methods)
                if (candidate.IsVirtual
                    && candidate.Name == called.Name
                    && candidate.Signature is { } signature
                    && called.Signature is { } target
                    && comparer.Equals(signature, target))
                    reach(candidate);
        }
    }

    private static void NameSignature(MethodSignature? signature, Action<TypeDefinition?> name)
    {
        if (signature is null) return;

        name(OwnDefinitions.FindType(signature.ReturnType));
        foreach (var parameter in signature.ParameterTypes)
            name(OwnDefinitions.FindType(parameter));
    }
}
