using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Analysis;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Reflection;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Finds where a delegate the program makes may reach a framework equality or hash operation.</summary>
internal static class DelegateComparisons
{
    private const string IdentityComparer = "System.Collections.Generic.ReferenceEqualityComparer";

    // The framework types that hash or compare what they hold.
    private static readonly string[] HashedOwners =
    [
        "Dictionary`", "HashSet`", "Hashtable", "SortedSet`", "SortedDictionary`", "Lookup`", "KeyedCollection`",
        "EqualityComparer`"
    ];

    // The framework members that compare the values passed to them.
    private static readonly HashSet<string> EqualityMembers = new(StringComparer.Ordinal)
    {
        "Equals", "GetHashCode", "ReferenceEquals", "op_Equality", "op_Inequality", "Contains", "IndexOf",
        "LastIndexOf", "Remove", "Distinct", "Union", "Intersect", "Except", "GroupBy", "ToDictionary", "ToHashSet",
        "ToLookup", "SequenceEqual"
    };

    // The framework's comparers. They compare the values passed to them and are never compared themselves.
    private static readonly HashSet<string> Comparers = new(StringComparer.Ordinal)
    {
        "System.Collections.Generic.EqualityComparer`1", "System.Collections.Generic.IEqualityComparer`1",
        "System.Collections.IEqualityComparer", IdentityComparer,
        "System.StringComparer"
    };

    /// <summary>
    ///     Describes the first such operation and its method. Returns <c>null</c> if there is none. A table that
    ///     compares keys by identity counts only if a delegate may have several host objects.
    /// </summary>
    public static string? FirstIn(ModuleDefinition module, bool keepsIdentity)
    {
        var reach = new Lazy<ObjectReach>(() => ObjectReach.Of(module));
        var byIdentity = keepsIdentity ? FindIdentityTables(module) : [];
        foreach (var method in module.GetAllTypes().SelectMany(type => type.Methods))
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
                if (instruction is
                    {
                        OpCode.Code: CilCode.Call or CilCode.Callvirt or CilCode.Newobj,
                        Operand: IMethodDescriptor called
                    }
                    && called is not MethodDefinition
                    && AsksEquality(called)
                    && !byIdentity.Contains(called.DeclaringType?.FullName ?? string.Empty)
                    && MayCompareDelegate(reach, body, instruction, called))
                    return $"{called.DeclaringType?.FullName}::{called.Name} in {method.FullName}";
        }

        return null;
    }

    // The constructed table types that every constructor call of the module gives the framework's identity comparer.
    private static HashSet<string> FindIdentityTables(ModuleDefinition module)
    {
        HashSet<string> byIdentity = new(StringComparer.Ordinal);
        HashSet<string> others = new(StringComparer.Ordinal);
        foreach (var method in module.GetAllTypes().SelectMany(type => type.Methods))
        {
            if (method.CilMethodBody is not { Instructions: var il }) continue;

            for (var at = 0; at < il.Count; at++)
            {
                if (il[at] is not { OpCode.Code: CilCode.Newobj, Operand: IMethodDescriptor { DeclaringType: { } table } made }
                    || !IsHashed(OwnerOf(made)))
                    continue;

                var given = at > 0 && il[at - 1] is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor comparer }
                                   && OwnerOf(comparer) == IdentityComparer;
                (given ? byIdentity : others).Add(table.FullName);
            }
        }

        byIdentity.ExceptWith(others);

        return byIdentity;
    }

    private static bool AsksEquality(IMethodDescriptor called)
    {
        var owner = OwnerOf(called);

        return IsHashed(owner)
               || (owner.StartsWith("System", StringComparison.Ordinal)
                   && EqualityMembers.Contains(called.Name?.ToString() ?? string.Empty));
    }

    // The declared types are checked first because they can rule a delegate out. Otherwise the values that reach each
    // operand across the program decide.
    private static bool MayCompareDelegate(
        Lazy<ObjectReach> reach, CilMethodBody body, CilInstruction call, IMethodDescriptor called)
    {
        if (called.Signature is not { } signature) return true;

        var context = GenericContext.FromMethod(called);
        List<TypeSignature> parameters =
            [.. signature.ParameterTypes.Select(parameter => parameter.InstantiateGenericTypes(context))];

        List<TypeSignature> declared = [.. parameters.Where((parameter, at) => IsCompared(called, at, parameter))];
        if (called.DeclaringType is ITypeDefOrRef owner) declared.Add(owner.ToTypeSignature(false));
        if (called is MethodSpecification { Signature: { } instance }) declared.AddRange(instance.TypeArguments);
        if (!declared.Any(ObjectBounds.MayHoldDelegate)) return false;

        // The engine implements delegate operators itself and they differ only if an operand may be a copy from the
        // host. Framework comparisons differ for any delegate because each pass to the host makes a new copy.
        var runsInEngine = IsDelegateOperator(called);
        var receiverCompared = !Comparers.Contains(OwnerOf(called)) && !IsTableMember(called);
        var operands = parameters.Count + (signature.HasThis && call.OpCode.Code != CilCode.Newobj ? 1 : 0);
        for (var depth = 0; depth < operands; depth++)
        {
            var compared = depth < parameters.Count
                ? IsCompared(called, parameters.Count - 1 - depth, parameters[parameters.Count - 1 - depth])
                : receiverCompared;
            var kinds = reach.Value.Reaching(body, call, depth);
            if (compared && kinds.HasFlag(ObjectKinds.Delegate)
                         && (!runsInEngine || kinds.HasFlag(ObjectKinds.Host)))
                return true;
        }

        return false;
    }

    private static bool IsDelegateOperator(IMethodDescriptor called)
    {
        var owner = OwnerOf(called);

        return owner is "System.Delegate" or "System.MulticastDelegate"
               && called.Name?.ToString() is "op_Equality" or "op_Inequality" or "GetHashCode";
    }

    // The definition's name is used because a generic instance's full name includes its type arguments.
    private static string OwnerOf(IMethodDescriptor called)
    {
        return FrameworkTypes.OpenType(called.DeclaringType)?.FullName ?? string.Empty;
    }

    // Delegate parameters are run and not compared. A dictionary compares its keys but not its values.
    private static bool IsCompared(IMethodDescriptor called, int at, TypeSignature parameter)
    {
        return !PassedDelegates.IsDelegate(parameter) && !IsStoredValue(called, at);
    }

    // A table compares what it contains. It is itself compared only by the members it has from Object.
    private static bool IsTableMember(IMethodDescriptor called)
    {
        return IsHashed(OwnerOf(called)) && called.Name?.ToString() is not ("Equals" or "GetHashCode");
    }

    private static bool IsHashed(string owner)
    {
        return HashedOwners.Any(one => owner.Contains(one, StringComparison.Ordinal));
    }

    private static bool IsStoredValue(IMethodDescriptor called, int at)
    {
        return OwnerOf(called) is "System.Collections.Generic.Dictionary`2"
                   or "System.Collections.Concurrent.ConcurrentDictionary`2"
               && called.Name?.ToString() is not ("ContainsValue" or "TryUpdate" or "AddOrUpdate")
               && called.Signature!.ParameterTypes[at]
                   is GenericParameterSignature { ParameterType: GenericParameterType.Type, Index: 1 };
    }
}
