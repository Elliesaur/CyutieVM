using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Collections;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Front.Text;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Calls the program's own routine in place of a framework member that the engine cannot run or could only run on a
///     copy of engine data.
/// </summary>
internal sealed class FrameworkRoutineRewrite : IInputRewrite
{
    private const string ArrayName = "System.Array";

    private const string ElementArrayName = "!!0[]";

    private const string ObjectName = "System.Object";

    private static readonly Dictionary<(string Type, string Member), (Type Template, string Routine)> Routines = new()
    {
        [("System.MemoryExtensions", "AsSpan")] = (typeof(SpanRoutines), nameof(SpanRoutines.AsSpan)),
        [("System.MemoryExtensions", "Trim")] = (typeof(SpanRoutines), nameof(SpanRoutines.Trim)),
        [("System.MemoryExtensions", "TrimStart")] = (typeof(SpanRoutines), nameof(SpanRoutines.TrimStart)),
        [("System.MemoryExtensions", "TrimEnd")] = (typeof(SpanRoutines), nameof(SpanRoutines.TrimEnd)),
        [("System.String", "op_Implicit")] = (typeof(SpanRoutines), nameof(SpanRoutines.FromText)),
        [("System.ReadOnlySpan`1<System.Char>", "ToString")] = (typeof(SpanRoutines), nameof(SpanRoutines.Text)),
        [("System.Span`1<System.Char>", "ToString")] = (typeof(SpanRoutines), nameof(SpanRoutines.Text)),
        [("System.Int32", "TryFormat")] = (typeof(SpanRoutines), nameof(SpanRoutines.TryFormat)),
        [("System.Int64", "TryFormat")] = (typeof(SpanRoutines), nameof(SpanRoutines.TryFormat)),
        [("System.Linq.Enumerable", "Sum")] = (typeof(NullableRoutines), nameof(NullableRoutines.Sum)),
        [("System.Linq.Enumerable", "Average")] = (typeof(NullableRoutines), nameof(NullableRoutines.Average)),
        [("System.Linq.Enumerable", "Max")] = (typeof(NullableRoutines), nameof(NullableRoutines.Max)),
        [("System.Linq.Enumerable", "Min")] = (typeof(NullableRoutines), nameof(NullableRoutines.Min)),
        [("System.Linq.Enumerable", "SelectMany")] = (typeof(QueryRoutines), nameof(QueryRoutines.SelectMany)),
        [("System.Array", "Copy")] = (typeof(ArrayRoutines), nameof(ArrayRoutines.Copy)),
        [("System.Array", "Clone")] = (typeof(ArrayRoutines), nameof(ArrayRoutines.Clone)),
        [("System.Array", "GetEnumerator")] = (typeof(ArrayRoutines), nameof(ArrayRoutines.GetEnumerator)),
        [("System.Array", "CopyTo")] = (typeof(ArrayRoutines), nameof(ArrayRoutines.CopyTo)),
        [("System.Array", "Resize")] = (typeof(ArrayRoutines), nameof(ArrayRoutines.Resize)),
        [("System.Collections.Generic.CollectionExtensions", "GetValueOrDefault")] =
            (typeof(DictionaryRoutines), nameof(DictionaryRoutines.GetValueOrDefault)),
        [("System.Runtime.InteropServices.CollectionsMarshal", "SetCount")] =
            (typeof(ListRoutines), nameof(ListRoutines.SetCount))
    };

    public void Apply(RewriteContext context)
    {
        var module = context.Module;
        List<Site> sites = [];
        foreach (var method in module.GetAllTypes().SelectMany(type => type.Methods))
        {
            if (method.CilMethodBody is not { } body) continue;

            for (var at = 0; at < body.Instructions.Count; at++)
                if (SiteAt(body, at) is { } site)
                    sites.Add(site);
        }

        if (sites.Count == 0) return;

        Dictionary<Type, TypeDefinition> hosts = sites.GroupBy(site => site.Template).ToDictionary(
            group => group.Key,
            group => RoutineCloner.Add(module, group.Key.Name, group.Key,
                group.Select(site => site.Routine).ToHashSet(StringComparer.Ordinal)));
        HashSet<MethodDefinition> used = new(ReferenceEqualityComparer.Instance);
        foreach (var site in sites)
        {
            var callee = site.Callee;
            if (FindRoutine(hosts[site.Template], site) is not { } routine) continue;

            // A value type's member takes an address and the routine takes the value.
            if (callee.Signature!.HasThis && !site.Owner.IsClass())
            {
                var taken = callee.Signature.ParameterTypes.Count;
                if (LiftedBody.Of(site.Body).Stack.Find(site.Call, taken) is not
                    { OpCode.Code: CilCode.Ldloca or CilCode.Ldloca_S or CilCode.Ldarga or CilCode.Ldarga_S } receiver)
                    continue;

                receiver.BecomeValueLoad();
            }

            // The prefix becomes the call to keep branches to it valid with nothing between the arguments and the call.
            site.Call.Become(CilOpCodes.Call, routine);
            if (site.Prefix is { } prefix)
            {
                prefix.Become(CilOpCodes.Call, routine);
                site.Call.Become(CilOpCodes.Nop, null);
            }

            // If the routine returns the array type it makes, a following cast to that type has nothing to test.
            if (CastToReturned(site, routine) is { } cast) cast.Become(CilOpCodes.Nop, null);

            // A routine is in a separate type and must have access to the nested types it is instantiated over.
            CrossedTargets.RaiseArguments(routine);
            used.Add(routine as MethodDefinition ?? (MethodDefinition)((MethodSpecification)routine).Method!);
        }

        foreach (var body in sites.Select(site => site.Body).Distinct()) body.Instructions.CalculateOffsets();

        foreach (var host in hosts.Values)
        {
            var (methods, types) = RoutineCloner.Reached(host, host.Methods.Where(used.Contains));
            foreach (var unused in host.Methods.Except(methods).ToList()) host.Methods.Remove(unused);
            foreach (var unused in host.NestedTypes.Except(types).ToList()) host.NestedTypes.Remove(unused);

            // A member listed by name may have no routine for its parameters.
            if (host.Methods.Count == 0) module.TopLevelTypes.Remove(host);
        }
    }

    // A member called through `constrained.` belongs to the constrained type. C# calls a span's `ToString` like that.
    private static Site? SiteAt(CilMethodBody body, int at)
    {
        var code = body.Instructions;
        if (code[at] is not { OpCode.Code: CilCode.Call or CilCode.Callvirt, Operand: IMethodDescriptor callee })
            return null;

        var prefix = at > 0 && code[at - 1].OpCode.Code == CilCode.Constrained ? code[at - 1] : null;
        var owner = prefix?.Operand as ITypeDefOrRef ?? callee.DeclaringType as ITypeDefOrRef;

        return owner?.FullName is { } type
               && Routines.TryGetValue((type, callee.Name?.ToString() ?? string.Empty), out var routine)
               && (routine.Template != typeof(DictionaryRoutines) || NamesOwnedStruct(callee))
            ? new Site(body, code[at], prefix, owner, routine.Template, routine.Routine)
            : null;
    }

    // Only a dictionary over a struct the engine owns is read by a routine. Those are program structs and value tuples.
    private static bool NamesOwnedStruct(IMethodDescriptor callee)
    {
        return callee is MethodSpecification { Signature: { } instance }
               && instance.TypeArguments.Any(argument =>
                   FrameworkTuples.IsTuple(argument)
                   || argument is TypeDefOrRefSignature { Type: TypeDefinition { IsValueType: true, IsEnum: false } });
    }

    // Picks the overload that takes the receiver first and is instantiated like the member. A generic array overload is
    // used when all System.Array arguments share one element type.
    private static IMethodDescriptor? FindRoutine(TypeDefinition host, Site site)
    {
        var specification = site.Callee as MethodSpecification;
        var member = specification?.Method ?? site.Callee;
        if (member.Signature is not { } signature) return null;

        List<string?> wanted = [.. signature.ParameterTypes.Select(parameter => parameter.FullName)];
        if (signature.HasThis) wanted.Insert(0, site.Owner.FullName);

        MethodDefinition? Find(int generics, IEnumerable<string?> taking, params string?[] returning)
        {
            return host.Methods.FirstOrDefault(candidate =>
                candidate.Name == site.Routine
                && candidate.Signature is { } taken
                && taken.GenericParameterCount == generics
                && returning.Contains(taken.ReturnType.FullName)
                && taken.ParameterTypes.Select(parameter => parameter.FullName).SequenceEqual(taking));
        }

        var returned = signature.ReturnType.FullName;
        if (Find(signature.GenericParameterCount, wanted, returned) is { } routine)
            return specification?.Signature is { } instance
                ? routine.MakeGenericInstanceMethod([.. instance.TypeArguments])
                : routine;

        if (signature.GenericParameterCount != 0 || ElementOfArrays(site, wanted) is not { } element) return null;

        var taking = wanted.Select(one => one == ArrayName ? ElementArrayName : one);
        var returnType = returned == ArrayName ? ElementArrayName : returned;
        var untypedReturn = returned is ArrayName or ObjectName ? ElementArrayName : null;

        return Find(1, taking, returnType, untypedReturn) is { } typed
            ? typed.MakeGenericInstanceMethod([element])
            : null;
    }

    // The castclass right after the call to the array type the routine is instantiated to return.
    private static CilInstruction? CastToReturned(Site site, IMethodDescriptor routine)
    {
        var code = site.Body.Instructions;
        var at = code.IndexOf(site.Call) + 1;

        return routine is MethodSpecification
               {
                   Signature.TypeArguments: [var element],
                   Method.Signature.ReturnType: SzArrayTypeSignature { BaseType: GenericParameterSignature }
               }
               && at < code.Count
               && code[at] is { OpCode.Code: CilCode.Castclass, Operand: ITypeDefOrRef target } cast
               && SignatureComparer.Default.Equals(target.ToTypeSignature(false), element.MakeSzArrayType())
            ? cast
            : null;
    }

    // Returns the element type shared by every argument passed as System.Array.
    private static TypeSignature? ElementOfArrays(Site site, IReadOnlyList<string?> wanted)
    {
        var stack = LiftedBody.Of(site.Body).Stack;
        TypeSignature? element = null;
        for (var place = 0; place < wanted.Count; place++)
        {
            if (wanted[place] != ArrayName) continue;
            if (stack.Find(site.Call, wanted.Count - 1 - place) is not { } producer
                || StackProducers.TypeOf(producer, site.Body) is not SzArrayTypeSignature { BaseType: var held }
                || (element is not null && !SignatureComparer.Default.Equals(element, held)))
                return null;

            element = held;
        }

        return element;
    }

    private sealed record Site(
        CilMethodBody Body,
        CilInstruction Call,
        CilInstruction? Prefix,
        ITypeDefOrRef Owner,
        Type Template,
        string Routine)
    {
        public IMethodDescriptor Callee => (IMethodDescriptor)Call.Operand!;
    }
}
