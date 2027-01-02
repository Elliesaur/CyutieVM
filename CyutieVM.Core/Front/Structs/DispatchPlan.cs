using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Compile.ExceptionHandling;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Reflection;

namespace CyutieVM.Core.Front.Structs;

/// <summary>Gives each dispatch slot of a module's classes one index that every type filling it agrees on.</summary>
internal sealed class DispatchPlan
{
    private static readonly ConditionalWeakTable<ModuleDefinition, DispatchPlan> Plans = new();

    private static readonly object Reading = new();

    private readonly Dictionary<MethodDefinition, int> _contracts = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TypeDefinition, int> _widths = new(ReferenceEqualityComparer.Instance);
    private readonly int _types;

    private DispatchPlan(IReadOnlyList<TypeDefinition> types)
    {
        _types = types.Count;

        List<TypeDefinition> classes = [.. types.Where(type => !type.IsInterface && !type.IsValueType)];
        Dictionary<TypeDefinition, HashSet<int>> occupied = new(ReferenceEqualityComparer.Instance);
        foreach (var type in classes) occupied[type] = [.. Enumerable.Range(0, ClassSlots(type).Count)];

        foreach (var contract in Contracts(types))
        {
            List<TypeDefinition> filling = [.. classes.Where(type => Filled(type, contract) is not null)];
            if (filling.Count == 0) continue;

            var index = 0;
            while (filling.Any(type => occupied[type].Contains(index))) index++;

            _contracts[contract] = index;
            foreach (var type in filling) occupied[type].Add(index);
        }

        foreach (var type in classes)
        {
            if (!Headed(type)) continue;

            var root = RootOf(type);
            var width = occupied[type].Count == 0 ? 0 : occupied[type].Max() + 1;
            _widths[root] = _widths.TryGetValue(root, out var widest) ? Math.Max(widest, width) : width;
        }
    }

    /// <summary>Reads the plan of a type's module or of the type alone if it has none.</summary>
    public static DispatchPlan For(TypeDefinition type)
    {
        if (type.DeclaringModule is not { } module) return new DispatchPlan([.. Enclosed(Outermost(type))]);

        List<TypeDefinition> types = [.. module.GetAllTypes()];
        lock (Reading)
        {
            if (Plans.TryGetValue(module, out var plan) && plan._types == types.Count) return plan;

            plan = new DispatchPlan(types);
            Plans.AddOrUpdate(module, plan);

            return plan;
        }
    }

    /// <summary>
    ///     Returns a class's dispatch slots as introducing virtual, implementation and index. No other type has any.
    /// </summary>
    public IReadOnlyList<(MethodDefinition Root, MethodDefinition Impl, int Index)> SlotsOf(TypeDefinition type)
    {
        if (type.IsInterface || type.IsValueType) return [];

        List<(MethodDefinition, MethodDefinition, int)> slots = [];
        var classSlots = ClassSlots(type);
        for (var index = 0; index < classSlots.Count; index++)
            slots.Add((classSlots[index].Root, classSlots[index].Impl, index));

        HashSet<int> taken = [.. Enumerable.Range(0, classSlots.Count)];
        foreach (var contract in Contracts(UserHierarchy(type)))
        {
            if (Filled(type, contract) is not { } impl) continue;

            var index = _contracts.TryGetValue(contract, out var planned) ? planned : Free(taken);
            if (!taken.Add(index))
                throw new InvalidOperationException(
                    $"'{type.FullName}' fills '{contract.FullName}' at dispatch index {index} but another of its slots "
                    + "already holds that index.");

            slots.Add((contract, impl, index));
        }

        return slots;
    }

    /// <summary>
    ///     Returns <c>null</c> for a hierarchy with no header and otherwise the number of dispatch slots a type's
    ///     header contains.
    /// </summary>
    public int? HeaderOf(TypeDefinition type)
    {
        if (type.IsValueType) return null;

        var own = SlotsOf(type);
        var needs = own.Count == 0 ? 0 : own.Max(slot => slot.Index) + 1;
        var root = RootOf(type);

        if (!_widths.TryGetValue(root, out var width))
            return Headed(type) ? needs : null;

        if (needs > width)
            throw new InvalidOperationException(
                $"'{type.FullName}' needs {needs} dispatch slots but the hierarchy it belongs to holds {width}. A "
                + "field of a type above it would move.");

        return width;
    }

    /// <summary>Returns a type's class slots with the root level first.</summary>
    public static IReadOnlyList<(MethodDefinition Root, MethodDefinition Impl)> ClassSlots(TypeDefinition type)
    {
        List<MethodDefinition> roots = [];
        List<MethodDefinition> impls = [];
        foreach (var level in UserHierarchy(type))
        foreach (var method in level.Methods)
        {
            if (!method.IsVirtual || method.Signature is null) continue;

            // An explicit override such as a covariant return names the slot it fills under any method name.
            var named = level.MethodImplementations
                .Where(implementation => ReferenceEquals(implementation.Body, method))
                .Select(implementation => implementation.Declaration)
                .OfType<MethodDefinition>()
                .ToList();
            // This follows how the CLR lays out a method table.
            var existing = named.Count > 0
                ? Enumerable.Range(0, impls.Count).FirstOrDefault(
                    at => named.Any(declared => ReferenceEquals(declared, roots[at])
                                                || ReferenceEquals(declared, impls[at])), -1)
                : method.IsNewSlot
                    ? -1
                    : impls.FindLastIndex(slot => Overrides(slot, method));
            if (existing >= 0)
            {
                impls[existing] = method;
            }
            else
            {
                roots.Add(method);
                impls.Add(method);
            }
        }

        return [.. roots.Zip(impls)];
    }

    public static bool Headed(TypeDefinition type)
    {
        return HeadedByItself(type) || TypeTestQuestions.Applies(type);
    }

    public static bool HeadedByItself(TypeDefinition type)
    {
        return ClassSlots(type).Count > 0
               || Contracts(UserHierarchy(type)).Any(contract => Filled(type, contract) is not null)
               || ExceptionTypeTable.DerivesFromException(type)
               || HostObjectsRewrite.HasHolder(type)
               || IdentityQuestions.Applies(type);
    }

    public static List<TypeDefinition> UserHierarchy(TypeDefinition type)
    {
        var chain = new List<TypeDefinition>();
        for (var current = type; current is not null; current = current.BaseType as TypeDefinition)
            chain.Insert(0, current);

        return chain;
    }

    // A specialized clone is in no module and shares its header with the types cloned beside it.
    private static TypeDefinition Outermost(TypeDefinition type)
    {
        var outer = type;
        while (outer.DeclaringType is { } above) outer = above;

        return outer;
    }

    private static IEnumerable<TypeDefinition> Enclosed(TypeDefinition type)
    {
        yield return type;

        foreach (var nested in type.NestedTypes)
        foreach (var inner in Enclosed(nested))
            yield return inner;
    }

    private static TypeDefinition RootOf(TypeDefinition type)
    {
        var current = type;
        while (current.BaseType is TypeDefinition above) current = above;

        return current;
    }

    private static List<MethodDefinition> Contracts(IEnumerable<TypeDefinition> types)
    {
        HashSet<TypeDefinition> seen = new(ReferenceEqualityComparer.Instance);
        List<TypeDefinition> interfaces = [];
        foreach (var type in types) Gather(type, seen, interfaces);

        interfaces.Sort(static (left, right) => string.CompareOrdinal(left.FullName, right.FullName));

        return [.. interfaces.SelectMany(contract => contract.Methods)
            .Where(method => method.IsVirtual && method.Signature is not null)];
    }

    private static void Gather(TypeDefinition type, HashSet<TypeDefinition> seen, List<TypeDefinition> into)
    {
        if (type.IsInterface && seen.Add(type)) into.Add(type);

        foreach (var implementation in type.Interfaces)
        {
            if (implementation.Interface is not TypeDefinition contract) continue;

            Gather(contract, seen, into);
        }
    }

    private static MethodDefinition? Filled(TypeDefinition type, MethodDefinition contract)
    {
        MethodDefinition? filled = null;
        foreach (var level in UserHierarchy(type))
        {
            MethodDefinition? here = null;
            foreach (var implementation in level.MethodImplementations)
                if (ReferenceEquals(implementation.Declaration, contract)
                    && implementation.Body is MethodDefinition body)
                    here = body;

            if (here is null)
                foreach (var method in level.Methods)
                    if (method.IsVirtual && method.Signature is not null && Overrides(contract, method))
                        here = method;

            if (here is not null) filled = here;
        }

        // A class that declares nothing for an interface member runs its default body.
        filled ??= contract is { IsAbstract: false, CilMethodBody: not null } ? contract : null;

        return filled is { IsAbstract: false } && Implements(type, contract) ? filled : null;
    }

    private static bool Implements(TypeDefinition type, MethodDefinition contract)
    {
        if (contract.DeclaringType is not { } declared) return false;

        HashSet<TypeDefinition> seen = new(ReferenceEqualityComparer.Instance);
        List<TypeDefinition> reached = [];
        foreach (var level in UserHierarchy(type)) Gather(level, seen, reached);

        return reached.Contains(declared);
    }

    private static int Free(HashSet<int> taken)
    {
        var index = 0;
        while (taken.Contains(index)) index++;

        return index;
    }

    private static bool Overrides(MethodDefinition slotMethod, MethodDefinition candidate)
    {
        if (slotMethod.Name?.ToString() != candidate.Name?.ToString()) return false;

        MethodSignature a = slotMethod.Signature!, b = candidate.Signature!;
        if (a.ParameterTypes.Count != b.ParameterTypes.Count) return false;
        for (var i = 0; i < a.ParameterTypes.Count; i++)
            if (!SignatureComparer.Default.Equals(a.ParameterTypes[i], b.ParameterTypes[i]))
                return false;

        return true;
    }
}
