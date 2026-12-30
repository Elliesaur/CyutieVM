using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Reflection;

namespace CyutieVM.Core.Front.Generics;

/// <summary>Decides which value tuples of a module an owned struct can replace.</summary>
internal static class FrameworkTuples
{
    private static readonly string[] Names =
    [
        "ValueTuple`2", "ValueTuple`3", "ValueTuple`4", "ValueTuple`5", "ValueTuple`6", "ValueTuple`7"
    ];

    private static readonly string[] Sequences =
        ["IEnumerable`1", "IEnumerator`1", "IReadOnlyCollection`1", "IReadOnlyList`1", "IReadOnlySet`1"];

    public static bool IsTuple(ITypeDescriptor? type)
    {
        var open = type is GenericInstanceTypeSignature generic ? generic.GenericType : type;

        return open is not null && Names.Any(name => open.IsTypeOf("System", name));
    }

    /// <summary>
    ///     Returns the tuples that the module boxes, passes to the framework or uses through a member the owned struct
    ///     lacks. A library's public signatures keep theirs.
    /// </summary>
    public static HashSet<string> Crossing(ModuleDefinition module, bool library)
    {
        var published = library ? Published(module) : [];

        Dictionary<MethodDefinition, Dictionary<string, TypeSignature>> named = new(ReferenceEqualityComparer.Instance);
        List<(MethodDefinition Method, CilInstruction Call)> queries = [];
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body || IsUntypedCurrent(type, method)) continue;

            Dictionary<string, TypeSignature> tuples = new(StringComparer.Ordinal);
            StackProducers? stack = null;
            foreach (var instruction in body.Instructions)
                if (IsTupleQuery(instruction)) queries.Add((method, instruction));
                else if (!IsTextOnlyTupleBox(body, instruction, ref stack)) CollectCrossing(instruction, tuples);
            named[method] = tuples;
        }

        // Passing a tuple to the framework can leave another query unsupported. The loop repeats until nothing changes.
        // Query placement must not read passed tuples meanwhile.
        var elements = new OwnedElements(module, new HashSet<string>(StringComparer.Ordinal));
        do Instantiate(named);
        while (CountUnsupported(queries, named, published, elements));

        return CrossingNames(named, published);
    }

    private static Dictionary<string, TypeSignature> Published(ModuleDefinition module)
    {
        Dictionary<string, TypeSignature> published = new(StringComparer.Ordinal);
        foreach (var type in module.GetAllTypes().Where(IsVisible))
        {
            foreach (var method in type.Methods.Where(method => method.IsPublic || method.IsFamily
                                                                 || method.IsFamilyOrAssembly))
            {
                if (method.Signature is not { } signature) continue;

                CollectTuples(signature.ReturnType, published);
                foreach (var parameter in signature.ParameterTypes) CollectTuples(parameter, published);
            }

            foreach (var field in type.Fields.Where(field => field.IsPublic || field.IsFamily
                                                             || field.IsFamilyOrAssembly))
                if (field.Signature is { } held)
                    CollectTuples(held.FieldType, published);
        }

        return published;
    }

    private static bool IsVisible(TypeDefinition type)
    {
        for (var level = type; level is not null; level = level.DeclaringType)
            if (!(level.IsPublic || level.IsNestedPublic || level.IsNestedFamily || level.IsNestedFamilyOrAssembly))
                return false;

        return true;
    }

    // A tuple boxed only to be written as text uses the owned tuple's text.
    private static bool IsTextOnlyTupleBox(CilMethodBody body, CilInstruction instruction, ref StackProducers? stack)
    {
        if (instruction is not { OpCode.Code: CilCode.Box, Operand: TypeSpecification { Signature: { } boxed } }
            || !IsTuple(boxed))
            return false;

        stack ??= LiftedBody.Of(body).Stack;

        return BoxedTextRewrite.IsTextOnlyBox(stack, instruction);
    }

    private static HashSet<string> CrossingNames(
        Dictionary<MethodDefinition, Dictionary<string, TypeSignature>> named,
        Dictionary<string, TypeSignature> published)
    {
        return named.Values.SelectMany(tuples => tuples.Keys)
            .Concat(published.Keys)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static bool IsTupleQuery(CilInstruction instruction)
    {
        return instruction.Operand is MethodSpecification
               {
                   Method: MemberReference { DeclaringType: { } declaring }, Signature: { } generic
               }
               && declaring.IsTypeOf("System.Linq", "Enumerable")
               && generic.TypeArguments.Any(Mentions);
    }

    // Returns whether any query was counted.
    private static bool CountUnsupported(List<(MethodDefinition Method, CilInstruction Call)> queries,
        Dictionary<MethodDefinition, Dictionary<string, TypeSignature>> named,
        Dictionary<string, TypeSignature> published, OwnedElements elements)
    {
        var crossing = CrossingNames(named, published);
        var unsupported = queries.Where(query => !IsSupported(query.Call, crossing, elements)).ToList();
        foreach (var query in unsupported)
        {
            CollectCrossing(query.Call, named[query.Method]);
            queries.Remove(query);
        }

        return unsupported.Count > 0;
    }

    // A supported query has only tuples, groups of tuples or tuple free type arguments, no generic parameters and a
    // template that declares the operator.
    private static bool IsSupported(
        CilInstruction call, HashSet<string> crossing, OwnedElements elements)
    {
        var specification = (MethodSpecification)call.Operand!;
        var reference = (MemberReference)specification.Method!;
        var arguments = specification.Signature!.TypeArguments;
        if (arguments.Any(argument => argument.NamesGenericParameter() || !IsQueried(argument))) return false;

        bool Owned(TypeSignature tuple)
        {
            return IsTuple(tuple) && tuple.FullName is { } name && !crossing.Contains(name);
        }

        var source = arguments[0];
        var ownedSource = Owned(source)
                          || elements.Places(source, ElementRole.Collection)
                          || (GroupedOf(source) is { } grouped && (Owned(grouped) || elements.IsStruct(grouped)))
                          || (PairedOf(source) is { } paired
                              && paired.Any(one => Owned(one) || elements.IsStruct(one)));
        var structResult = arguments.Count > 1 && (Owned(arguments[^1]) || elements.IsStruct(arguments[^1]));

        var name = reference.Name?.ToString() ?? string.Empty;

        return QueryTemplates.For(name, arguments.Count, ownedSource, structResult, false) is { } template
               && QueryTemplates.Declares(template, reference);
    }

    private static bool IsQueried(TypeSignature argument)
    {
        return !Mentions(argument)
               || IsTuple(argument)
               || (argument is GenericInstanceTypeSignature { TypeArguments: [var key, _] }
                   && GroupedOf(argument) is { } grouped
                   && IsTuple(grouped)
                   && !Mentions(key))
               || (PairedOf(argument) is { } paired && paired.All(one => IsTuple(one) || !Mentions(one)));
    }

    private static IList<TypeSignature>? PairedOf(TypeSignature type)
    {
        return type is GenericInstanceTypeSignature { TypeArguments.Count: 2 } generic
               && generic.GenericType.IsTypeOf("System.Collections.Generic", "KeyValuePair`2")
            ? generic.TypeArguments
            : null;
    }

    private static TypeSignature? GroupedOf(TypeSignature type)
    {
        return type is GenericInstanceTypeSignature { TypeArguments: [_, var element] } generic
               && generic.GenericType.IsTypeOf("System.Linq", "IGrouping`2")
            ? element
            : null;
    }

    private static bool Mentions(TypeSignature signature)
    {
        Dictionary<string, TypeSignature> found = new(StringComparer.Ordinal);
        CollectTuples(signature, found);

        return found.Count > 0;
    }

    // Each call instantiates the callee's tuples with its own type arguments. Recursion stops at the depth cap.
    private static void Instantiate(Dictionary<MethodDefinition, Dictionary<string, TypeSignature>> named)
    {
        for (var round = 0; round < GenericInstantiationClosure.MaxDepth; round++)
        {
            var grew = false;
            foreach (var (caller, tuples) in named)
            foreach (var instruction in caller.CilMethodBody!.Instructions)
            {
                if (Called(instruction) is not { } call || !named.TryGetValue(call.Callee, out var open)) continue;

                foreach (var tuple in open.Values.ToList())
                {
                    var concrete = tuple.InstantiateGenericTypes(call.Context);
                    if (concrete.FullName is { } name) grew |= tuples.TryAdd(name, concrete);
                }
            }

            if (!grew) return;
        }
    }

    private static (MethodDefinition Callee, GenericContext Context)? Called(CilInstruction instruction)
    {
        var specification = instruction.Operand as MethodSpecification;
        var owner = (specification?.Method ?? instruction.Operand as IMethodDescriptor)?.DeclaringType is
            TypeSpecification { Signature: GenericInstanceTypeSignature generic }
            ? generic
            : null;
        if (owner is null && specification is null) return null;

        return OwnDefinitions.FindMethod(instruction.Operand) is { } callee
            ? (callee, new GenericContext(owner, specification?.Signature))
            : null;
    }

    private static void CollectCrossing(CilInstruction instruction, Dictionary<string, TypeSignature> crossing)
    {
        if (instruction.OpCode.Code is CilCode.Box or CilCode.Unbox or CilCode.Unbox_Any or CilCode.Isinst
                or CilCode.Castclass or CilCode.Ldtoken
            && instruction.Operand is TypeSpecification { Signature: { } named })
            CollectTuples(named, crossing);

        if (instruction.Operand is MethodSpecification { Signature: { } generic }
            && OwnDefinitions.FindMethod(instruction.Operand) is null)
            foreach (var argument in generic.TypeArguments)
                CollectTuples(argument, crossing);

        var member = instruction.Operand switch
        {
            MemberReference reference => reference,
            MethodSpecification { Method: MemberReference reference } => reference,
            _ => null
        };
        if (member is null || IsOwnedOwner(member)) return;

        var declaring = member.DeclaringType is TypeSpecification { Signature: { } declared } ? declared : null;
        if (declaring is not null && IsTuple(declaring))
        {
            if (!Declared(member)) CollectTuples(declaring, crossing);
            return;
        }

        if (declaring is not null) CollectTuples(declaring, crossing);

        // The signature must be instantiated. An enumerator's Current over a tuple names the tuple only then.
        var context = new GenericContext(declaring as GenericInstanceTypeSignature,
            (instruction.Operand as MethodSpecification)?.Signature);
        switch (member.Signature)
        {
            case MethodSignature signature:
                var instantiated = signature.InstantiateGenericTypes(context);
                CollectTuples(instantiated.ReturnType, crossing);
                foreach (var parameter in instantiated.ParameterTypes) CollectTuples(parameter, crossing);
                break;
            case FieldSignature field:
                CollectTuples(field.FieldType.InstantiateGenericTypes(context), crossing);
                break;
        }
    }

    private static void CollectTuples(TypeSignature signature, Dictionary<string, TypeSignature> crossing)
    {
        if (IsTuple(signature) && signature.FullName is { } name) crossing.TryAdd(name, signature);

        if (signature is GenericInstanceTypeSignature generic)
            foreach (var argument in generic.TypeArguments)
                CollectTuples(argument, crossing);
        else if (signature is TypeSpecificationSignature wrapper)
            CollectTuples(wrapper.BaseType, crossing);
    }

    // The owned replacement gives the untyped Current its own body because a foreach reads only the typed one.
    private static bool IsUntypedCurrent(TypeDefinition type, MethodDefinition method)
    {
        foreach (var implemented in type.MethodImplementations)
            if (ReferenceEquals(implemented.Body, method)
                && implemented.Declaration is { Name.Value: "get_Current", DeclaringType: { } contract }
                && contract.IsTypeOf("System.Collections", "IEnumerator"))
                return true;

        return false;
    }

    // These owners are rebuilt over the owned struct. A framework delegate target names the tuple itself.
    private static bool IsOwnedOwner(MemberReference member)
    {
        return member.DeclaringType is TypeSpecification { Signature: GenericInstanceTypeSignature generic }
               && (generic.GenericType is TypeDefinition
                   || (Sequences.Any(name => generic.GenericType.IsTypeOf("System.Collections.Generic", name))
                       && generic.TypeArguments.All(IsQueried))
                   || PassedDelegates.IsDelegate(generic)
                   || (generic.TypeArguments.Any(IsTuple)
                       && ConstructedTypeCloner.TemplateOf(generic.GenericType) is { } template
                       && QueryTemplates.Declares(template, member)));
    }

    private static bool Declared(MemberReference member)
    {
        var name = member.Name?.ToString() ?? string.Empty;

        return member.Signature switch
        {
            FieldSignature => name.StartsWith("Item", StringComparison.Ordinal),
            MethodSignature { ParameterTypes.Count: 0 } => name is ".ctor" or "GetHashCode" or "ToString",
            MethodSignature signature => name == ".ctor"
                                         || (name is "Equals" or "CompareTo" && signature.ParameterTypes.Count == 1
                                                                             && IsTuple(signature.ParameterTypes[0])),
            _ => false
        };
    }
}
