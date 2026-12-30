using AsmResolver.DotNet;
using AsmResolver.DotNet.Cloning;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Memory;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Arrays;

internal sealed class ArrayMarshalSynthesis : IInputRewrite
{
    private const string TypeName = "Arrays";

    private const string OutwardPrefix = "Outward";

    private const string OutwardListPrefix = "OutwardList";

    private const string InwardPrefix = "Inward";

    private const string FromHostPrefix = "FromHost";

    private const string ToHostPrefix = "ToHost";

    private static readonly HashSet<string> Listing = new(StringComparer.Ordinal)
    {
        "System.Collections.Generic.IEnumerable`1", "System.Collections.Generic.ICollection`1",
        "System.Collections.Generic.IList`1", "System.Collections.Generic.IReadOnlyCollection`1",
        "System.Collections.Generic.IReadOnlyList`1"
    };

    private static readonly HashSet<string> ReadOnlyListing = new(StringComparer.Ordinal)
    {
        "System.Collections.Generic.IEnumerable`1", "System.Collections.Generic.IReadOnlyCollection`1",
        "System.Collections.Generic.IReadOnlyList`1"
    };

    /// <summary>
    ///     Adds the copy routines a program needs. A build that reads a level's output copies no returned array in.
    /// </summary>
    public void Apply(RewriteContext context)
    {
        var module = context.Module;
        var crossing = context.Crossing();
        var entered = context.Entered();
        var copyReturnedArrays = !context.Options.ReadsLevelOutput;

        // The host can enter methods passed to it and virtual members of objects it keeps.
        var enterable = new HashSet<MethodDefinition>(
            entered.Concat(module.GetAllTypes().SelectMany(type => type.Methods)
                .Where(method => method is { IsVirtual: true, IsAbstract: false })),
            ReferenceEqualityComparer.Instance);
        var wanted = FindCopyOutTypes(module, crossing, enterable);
        var writes = FindCopyInTypes(module, crossing, enterable, copyReturnedArrays);

        // A delegate the host calls back copies array arguments in and a returned array out.
        foreach (var invoke in PassedDelegates.Of(module).Select(PassedDelegates.InvokeOf).OfType<MethodSignature>())
        {
            foreach (var parameter in invoke.ParameterTypes)
                if (parameter is SzArrayTypeSignature && CopiedElement(parameter) is { } passed)
                    writes.TryAdd(KeyOf(passed), passed);

            if (invoke.ReturnType is SzArrayTypeSignature && CopiedElement(invoke.ReturnType) is { } returned)
                wanted.TryAdd(KeyOf(returned), returned);
        }
        // An array literal that only an array of objects reaches is copied out where it is stored. The host owns it.
        foreach (var literal in module.GetAllTypes().SelectMany(type => type.Methods)
                     .Select(method => method.CilMethodBody).OfType<CilMethodBody>().SelectMany(HostedLiterals.In))
            if (CopiedElement(literal) is { } hosted)
                wanted.TryAdd(KeyOf(hosted), hosted);

        // Copying out a run of sequences uses the routines of the inner element type. A run that is copied in keeps the
        // host's sequences as host objects.
        Closed(wanted);
        if (wanted.Count == 0 && writes.Count == 0) return;

        var source = ModuleDefinition.FromFile(typeof(ArrayMarshal).Assembly.Location);
        var template = source.GetAllTypes().First(type => type.Name == nameof(ArrayMarshal));

        var host = new TypeDefinition(null, TypeName,
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed,
            module.CorLibTypeFactory.Object.Type);
        module.TopLevelTypes.Add(host);

        // The host receives an array of the program's own objects as a list.
        foreach (var (key, element) in wanted)
        {
            string[] copies = IsOwnClass(element) ? [OutwardListPrefix, InwardPrefix] : [OutwardPrefix, InwardPrefix];
            AddRoutines(host, template, copies, [OutwardPrefix, InwardPrefix], key, element);
        }

        foreach (var (key, element) in writes)
            AddRoutines(host, template, [FromHostPrefix, ToHostPrefix], [FromHostPrefix, ToHostPrefix], key, element);
    }

    /// <summary>Finds the copy routines of a compile by the element type each pair copies.</summary>
    public static IReadOnlyDictionary<string, (MethodDefinition Outward, MethodDefinition Inward)> In(
        IReadOnlyList<MethodDefinition> methods)
    {
        Dictionary<string, MethodDefinition> outward = new(StringComparer.Ordinal);
        Dictionary<string, MethodDefinition> inward = new(StringComparer.Ordinal);
        foreach (var method in methods)
        {
            if (method.DeclaringType?.Name != TypeName || method.Name?.ToString() is not { } name) continue;

            if (name.StartsWith(OutwardPrefix, StringComparison.Ordinal)) outward[CopiedKey(method)] = method;
            else if (name.StartsWith(InwardPrefix, StringComparison.Ordinal)) inward[CopiedKey(method)] = method;
        }

        Dictionary<string, (MethodDefinition, MethodDefinition)> pairs = new(StringComparer.Ordinal);
        foreach (var (element, routine) in outward)
            if (inward.TryGetValue(element, out var back))
                pairs[element] = (routine, back);

        return pairs;
    }

    /// <summary>Finds the routines that copy a host run into the engine and write it back by element type.</summary>
    public static IReadOnlyDictionary<string, (MethodDefinition FromHost, MethodDefinition ToHost)> FindHostRunRoutines(
        IReadOnlyList<MethodDefinition> methods)
    {
        Dictionary<string, MethodDefinition> laid = new(StringComparer.Ordinal);
        Dictionary<string, MethodDefinition> posted = new(StringComparer.Ordinal);
        foreach (var method in methods)
        {
            if (method.DeclaringType?.Name != TypeName || method.Name?.ToString() is not { } name) continue;

            if (name.StartsWith(FromHostPrefix, StringComparison.Ordinal)) laid[CopiedKey(method)] = method;
            else if (name.StartsWith(ToHostPrefix, StringComparison.Ordinal)) posted[CopiedKey(method)] = method;
        }

        Dictionary<string, (MethodDefinition, MethodDefinition)> pairs = new(StringComparer.Ordinal);
        foreach (var (element, routine) in laid)
            if (posted.TryGetValue(element, out var back))
                pairs[element] = (routine, back);

        return pairs;
    }

    /// <summary>Determines whether a parameter of a type takes an array as itself, a list over it or a span.</summary>
    public static bool IsPassedArray(TypeSignature declared)
    {
        return declared is SzArrayTypeSignature
               || (declared is GenericInstanceTypeSignature listed && IsListing(listed))
               || CopiedSpanElement(declared) is not null;
    }

    /// <summary>
    ///     Returns the element of the array, list or span a parameter takes. Other types give <c>null</c>.
    /// </summary>
    public static TypeSignature? PassedArrayElement(TypeSignature declared)
    {
        return declared switch
        {
            SzArrayTypeSignature array => array.BaseType,
            GenericInstanceTypeSignature { TypeArguments: [var argument] } listed
                when IsListing(listed) || listed.IsSpan() || listed.IsReadOnlySpan() => argument,
            _ => null
        };
    }

    /// <summary>Determines whether a type is one of the framework's list interfaces every array implements.</summary>
    public static bool IsListing(TypeSignature declared)
    {
        return declared is GenericInstanceTypeSignature { TypeArguments.Count: 1 } listed
               && Listing.Contains(listed.GenericType.FullName);
    }

    /// <summary>
    ///     Determines whether a parameter takes an array, list or span whose elements are themselves sequences.
    /// </summary>
    public static bool HoldsSequences(TypeSignature declared)
    {
        return PassedArrayElement(declared) is { } element && IsListing(element);
    }

    /// <summary>
    ///     Determines whether a type is one of the list interfaces through which the host only reads an array.
    /// </summary>
    public static bool IsReadOnlyListing(TypeSignature declared)
    {
        return declared is GenericInstanceTypeSignature { TypeArguments.Count: 1 } listed
               && ReadOnlyListing.Contains(listed.GenericType.FullName);
    }

    /// <summary>
    ///     Determines whether a parameter is an array of the program's own objects. The host can only receive one as a
    ///     list.
    /// </summary>
    public static bool CopiesAsList(TypeSignature declared)
    {
        return declared is SzArrayTypeSignature { BaseType: var element } && IsOwnClass(element);
    }

    /// <summary>
    ///     Determines whether an array can be passed through an entry. A returned array of program objects cannot.
    /// </summary>
    public static bool IsCopiedAtEntry(TypeSignature declared, bool isResult)
    {
        return declared is SzArrayTypeSignature && CopiedElement(declared) is { } element
                                                && !(isResult && IsOwnClass(element));
    }

    /// <summary>
    ///     Determines whether a method the host enters may return an array or list that a routine copies out.
    /// </summary>
    public static bool ReturnsCopiedArray(TypeSignature declared)
    {
        return IsCopiedAtEntry(declared, true)
               || (IsListing(declared) && CopiedElement(declared) is { } element && !IsOwnClass(element));
    }

    public static bool IsCopyRoutine(MethodDefinition method)
    {
        return method.DeclaringType?.Name == TypeName;
    }

    /// <summary>Returns the argument position of the host's run in a copy routine.</summary>
    public static int HeldRunOf(MethodDefinition routine)
    {
        return routine.Name?.ToString().StartsWith(ToHostPrefix, StringComparison.Ordinal) == true ? 1 : 0;
    }

    /// <summary>
    ///     Returns the element type of the array a method returns. It is <c>null</c> when no routine copies one.
    /// </summary>
    public static string? ReturnedElementType(IMethodDescriptor member)
    {
        return ReturnedArrayType(member) is { } returned ? ElementOf(returned) : null;
    }

    /// <summary>Returns the array type a method returns with its type arguments filled in.</summary>
    public static SzArrayTypeSignature? ReturnedArrayType(IMethodDescriptor member)
    {
        if (member.Signature is not { } signature) return null;

        return signature.ReturnType.InstantiateGenericTypes(GenericContext.FromMethod(member)) as SzArrayTypeSignature;
    }

    /// <summary>
    ///     Returns the element type of the array a parameter takes. It is <c>null</c> when no routine copies one.
    /// </summary>
    public static string? ElementOf(TypeSignature declared)
    {
        return CopiedElement(declared) is { } element ? KeyOf(element) : null;
    }

    /// <summary>
    ///     Returns the element type of a read only span parameter that the host can build from a copied array.
    /// </summary>
    public static string? SpanElementOf(TypeSignature declared)
    {
        return CopiedSpanElement(declared) is { } element ? KeyOf(element) : null;
    }

    private static TypeSignature? CopiedSpanElement(TypeSignature declared)
    {
        return (declared.IsReadOnlySpan() || declared.IsSpan())
               && declared is GenericInstanceTypeSignature { TypeArguments: [var element] }
            ? CopiedElement(new SzArrayTypeSignature(element))
            : null;
    }

    private static TypeSignature? CopiedElement(TypeSignature declared)
    {
        var element = declared switch
        {
            SzArrayTypeSignature array => array.BaseType,
            GenericInstanceTypeSignature { TypeArguments: [var argument] } listed
                when Listing.Contains(listed.GenericType.FullName) => argument,
            _ => null
        };

        return element is not null && TemplateOf(element) is not null ? element : null;
    }

    // The type whose routines are copied for this element. Strings and numbers use themselves and enums their
    // underlying number. Program or framework-only classes, boxed framework values and copied sequences use string.
    private static CorLibTypeSignature? TemplateOf(TypeSignature element)
    {
        if (element is CorLibTypeSignature corlib)
            return corlib.ElementType == ElementType.String || IsNumber(corlib) ? corlib : null;

        if (MetadataFacts.IsHostObjectSlot(element) || IsOwnClass(element) || IsFrameworkGenericClass(element)
            || HostValueLocals.IsHostSlotType(element) || IsCopiedSequence(element))
            return element.ContextModule?.CorLibTypeFactory.String;

        return element is TypeDefOrRefSignature { Type: { } named }
               && named.EnumUnderlyingType() is CorLibTypeSignature underlying
               && IsNumber(underlying)
            ? underlying
            : null;
    }

    // Each sequence in a run is passed like a single interface argument. The run is copied element by element.
    private static bool IsCopiedSequence(TypeSignature element)
    {
        return element is GenericInstanceTypeSignature { TypeArguments: [var inner] } listed
               && IsListing(listed) && TemplateOf(inner) is not null;
    }

    // The host makes instances of framework generic classes such as a task. A generic delegate is left out because the
    // program may have made it.
    private static bool IsFrameworkGenericClass(TypeSignature element)
    {
        return element is GenericInstanceTypeSignature { IsValueType: false, GenericType: TypeReference generic }
               && generic.ResolveDefinition() is { IsDelegate: false, IsInterface: false };
    }

    // Matches a program class or an interface only program classes implement. The host receives a stand-in for each
    // element.
    private static bool IsOwnClass(TypeSignature element)
    {
        return element is TypeDefOrRefSignature { Type: TypeDefinition { GenericParameters.Count: 0 } type }
               && TypeHierarchy.HoldsOnlyObjects(type);
    }

    private static void Closed(Dictionary<string, TypeSignature> elements)
    {
        var pending = new Queue<TypeSignature>(elements.Values);
        while (pending.TryDequeue(out var element))
            if (CopiedElement(element) is { } inner && elements.TryAdd(KeyOf(inner), inner))
                pending.Enqueue(inner);
    }

    private static bool IsNumber(CorLibTypeSignature type)
    {
        return CorLibScalars.Of(type.ElementType) is { IsNative: false };
    }

    private static string KeyOf(TypeSignature element)
    {
        return (element as CorLibTypeSignature)?.Name ?? element.FullName;
    }

    private static void AddRoutines(
        TypeDefinition host,
        TypeDefinition template,
        string[] prefixes,
        string[] names,
        string key,
        TypeSignature element)
    {
        var from = TemplateOf(element)!;
        var methods = prefixes.Select(prefix => template.Methods.First(method => method.Name == prefix + from.Name))
            .ToArray();
        var cloned = new MemberCloner(host.DeclaringModule!).Include(methods).Clone();

        for (var at = 0; at < methods.Length; at++)
        {
            var routine = (MethodDefinition)cloned.GetClonedMember(methods[at]);
            if (KeyOf(from) != key)
            {
                routine.Name = names[at] + key;
                ElementTypeSwap.Apply(routine, from, element);
            }

            host.Methods.Add(routine);
        }
    }

    // The key is read from the signature to follow a class that is renamed after the routine was added.
    private static string CopiedKey(MethodDefinition routine)
    {
        var copied = routine.Signature?.ParameterTypes is [SzArrayTypeSignature taken, ..]
            ? taken
            : routine.Signature?.ReturnType as SzArrayTypeSignature;

        return copied is null ? ElementNamed(routine.Name) : KeyOf(copied.BaseType);
    }

    private static string ElementNamed(string? routine)
    {
        if (routine is null) return string.Empty;

        foreach (var prefix in new[] { OutwardPrefix, InwardPrefix, FromHostPrefix, ToHostPrefix })
            if (routine.StartsWith(prefix, StringComparison.Ordinal))
                return routine[prefix.Length..];

        return string.Empty;
    }

    private static Dictionary<string, TypeSignature> FindCopyInTypes(
        ModuleDefinition module,
        IReadOnlySet<MethodDefinition> crossing,
        IReadOnlySet<MethodDefinition> entered,
        bool copyReturnedArrays)
    {
        Dictionary<string, TypeSignature> taken = new(StringComparer.Ordinal);
        Dictionary<string, TypeSignature> returned = new(StringComparer.Ordinal);
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.Signature is { } own)
                foreach (var parameter in own.ParameterTypes)
                    if (parameter is SzArrayTypeSignature && CopiedElement(parameter) is { } taking)
                        taken.TryAdd(KeyOf(taking), taking);

            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
            {
                if (instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)) continue;
                if (instruction.Operand is not IMethodDescriptor member) continue;
                if (OwnDefinitions.FindMethod(member) is { } called
                    && !crossing.Contains(called))
                    continue;

                if (ReturnedArrayType(member) is { } array && CopiedElement(array) is { } giving
                    && !IsOwnClass(giving))
                    returned.TryAdd(KeyOf(giving), giving);
            }
        }

        var writes = copyReturnedArrays
            ? returned
            : returned.Where(pair => taken.ContainsKey(pair.Key)).ToDictionary(StringComparer.Ordinal);

        foreach (var method in entered)
            if (method.Signature is { } signature)
                foreach (var parameter in signature.ParameterTypes)
                    if (IsCopiedAtEntry(parameter, false) && CopiedElement(parameter) is { } passed)
                        writes.TryAdd(KeyOf(passed), passed);

        return writes;
    }

    private static Dictionary<string, TypeSignature> FindCopyOutTypes(
        ModuleDefinition module, IReadOnlySet<MethodDefinition> crossing, IReadOnlySet<MethodDefinition> entered)
    {
        Dictionary<string, TypeSignature> wanted = new(StringComparer.Ordinal);

        // A method the host enters copies a returned array or sequence out at its entry.
        foreach (var method in entered)
            if (method.Signature?.ReturnType is { } returned && ReturnsCopiedArray(returned)
                                                             && CopiedElement(returned) is { } giving)
                wanted.TryAdd(KeyOf(giving), giving);

        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
            {
                if (instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt or CilCode.Newobj)) continue;
                if (instruction.Operand is not IMethodDescriptor member) continue;
                if (OwnDefinitions.FindMethod(member) is { } own && !crossing.Contains(own))
                    continue;
                if (member.Signature is not { } signature) continue;

                var generics = AsmResolver.DotNet.Signatures.GenericContext.FromMethod(member);
                foreach (var parameter in signature.ParameterTypes)
                {
                    var declared = parameter.InstantiateGenericTypes(generics);
                    if ((CopiedElement(declared) ?? CopiedSpanElement(declared)) is { } element)
                        wanted.TryAdd(KeyOf(element), element);
                }

                // A receiver of a listing interface may be an array the engine made. The module's own objects that
                // implement the interface are told apart at the call.
                if (signature.HasThis && member.DeclaringType is ITypeDefOrRef owner
                    && CopiedElement(owner.ToTypeSignature(false)) is { } listed)
                    wanted.TryAdd(KeyOf(listed), listed);
            }
        }

        return wanted;
    }
}
