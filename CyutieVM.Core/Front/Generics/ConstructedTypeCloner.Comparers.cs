using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Front.Generics;

internal sealed partial class ConstructedTypeCloner
{
    private static readonly string[] ComparerMembers = ["Standard", "Adopt", "CustomHash", "CustomSame", "get_Comparer"];

    // All types count if a generic method supplies a comparer over its own type parameter.
    private readonly HashSet<string> _compared = [];
    private bool _comparedOpenly;

    private void ReadComparers()
    {
        foreach (var type in _module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
            {
                if (instruction.Operand is MemberReference
                    {
                        Parent: TypeSpecification { Signature: GenericInstanceTypeSignature { TypeArguments.Count: > 0 } owner },
                        Signature: MethodSignature signature
                    } reference
                    && FrameworkName(owner.GenericType) is DictionaryName or HashSetName
                    && (reference.Name == "get_Comparer"
                        || signature.ParameterTypes.Any(parameter => IsInterface(parameter, "IEqualityComparer`1"))))
                {
                    Compares(owner.TypeArguments[0]);
                }
                // A comparer passed to a member such as ToDictionary compares the keys of the dictionary that the owned
                // query builds.
                else if (instruction.Operand is IMethodDescriptor { Signature: { } called } member
                         and not MethodDefinition
                         && ComparerParameterOf(member, called) is { TypeArguments: [var key] })
                {
                    Compares(key);
                }
            }
        }
    }

    private static GenericInstanceTypeSignature? ComparerParameterOf(IMethodDescriptor member, MethodSignature called)
    {
        var context = GenericContext.FromMethod(member);

        return called.ParameterTypes
            .Select(parameter => parameter.InstantiateGenericTypes(context))
            .OfType<GenericInstanceTypeSignature>()
            .FirstOrDefault(parameter => IsInterface(parameter, "IEqualityComparer`1"));
    }

    private void Compares(TypeSignature element)
    {
        if (element.NamesGenericParameter()) _comparedOpenly = true;
        else _compared.Add(RootName(element));
    }

    private string RootName(TypeSignature signature)
    {
        return signature switch
        {
            GenericInstanceTypeSignature generic => generic.GenericType.FullName,
            TypeDefOrRefSignature { Type: TypeDefinition definition } when _byClone.TryGetValue(definition, out var made) =>
                made.Open.FullName,
            _ => signature.FullName
        };
    }

    private void ShapeDelegateComparer(TypeDefinition comparer)
    {
        var hash = _module.DefaultImporter.ImportMethod(typeof(Delegate).GetMethod(nameof(GetHashCode), Type.EmptyTypes)!);
        foreach (var method in comparer.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
            {
                if (instruction.OpCode.Code == CilCode.Box)
                {
                    instruction.OpCode = CilOpCodes.Nop;
                    instruction.Operand = null;
                }
                else if (method.Name == "Hash"
                         && instruction is { OpCode.Code: CilCode.Callvirt, Operand: IMethodDescriptor { Name.Value: "GetHashCode" } })
                {
                    instruction.Operand = hash;
                }
            }
        }
    }

    private void FitComparer(TypeDefinition clone, TypeSignature element)
    {
        if (Declared(clone, "Standard") is not { } standard) return;

        if ((_comparedOpenly || _compared.Contains(RootName(element))) && StandardFor(element) is { } call
            && standard.CilMethodBody is { } body)
        {
            body.Instructions.Clear();
            body.Instructions.Add(CilOpCodes.Call, call);
            body.Instructions.Add(CilOpCodes.Ret);

            return;
        }

        foreach (var method in clone.Methods.ToList())
            if ((method.Name?.ToString() is { } name && ComparerMembers.Contains(name)) || TakesComparer(method))
                clone.Methods.Remove(method);

        if (clone.Fields.FirstOrDefault(field => field.Name == "_comparer") is { } stored)
            clone.Fields.Remove(stored);

        Forward(clone, "HashOf", "DefaultHash", 1);
        Forward(clone, "Same", "DefaultSame", 2);
        ReturnTrue(clone, "SameComparer");
    }

    // Keeps the comparer strategy the framework would use for the class. The other strategies refer to members the
    // class may lack.
    private void FitClassComparer(TypeDefinition clone, TypeSignature element)
    {
        Choose(clone, "Ordered", Implements(element, "IComparable`1") ? "GenericOrder" : "ObjectOrder",
            "GenericOrder", "ObjectOrder");
        Choose(clone, "Equated",
            Implements(element, "IEquatable`1") ? "GenericEquated"
            : AnyOverridesObject(element, "Equals", 1) ? "ObjectEquated"
            : "ReferenceEquated",
            "GenericEquated", "ObjectEquated", "ReferenceEquated");
        Choose(clone, "Hashed",
            AnyOverridesObject(element, "GetHashCode", 0) ? "ObjectHashed" : "IdentityHashed",
            "ObjectHashed", "IdentityHashed");
    }

    // Points the stub at the kept strategy and removes the rest of its family.
    private static void Choose(TypeDefinition clone, string stub, string kept, params string[] family)
    {
        if (Declared(clone, stub) is not { CilMethodBody: { } body } forwarding
            || Declared(clone, kept) is not { } target)
            return;

        body.Instructions.Clear();
        foreach (var parameter in forwarding.Parameters) body.Instructions.Add(CilOpCodes.Ldarg, parameter);
        body.Instructions.Add(CilOpCodes.Call, target);
        body.Instructions.Add(CilOpCodes.Ret);

        foreach (var strategy in family)
            if (strategy != kept && Declared(clone, strategy) is { } other)
                clone.Methods.Remove(other);
    }

    // An element may be an object of any class below the declared type.
    private bool AnyOverridesObject(TypeSignature element, string member, int parameters)
    {
        if (OverridesObject(element, member, parameters)) return true;

        return (element as TypeDefOrRefSignature)?.Type is TypeDefinition declared
               && _module.GetAllTypes().Any(
                   type => type is { IsInterface: false, IsValueType: false }
                           && !ReferenceEquals(type, declared)
                           && TypeHierarchy.Inherits(type, declared)
                           && OverridesObject(type.ToTypeSignature(), member, parameters));
    }

    // A framework base other than Object is assumed to override the member.
    private static bool OverridesObject(TypeSignature element, string member, int parameters)
    {
        for (var level = (element as TypeDefOrRefSignature)?.Type as TypeDefinition; level is not null;)
        {
            if (level.Methods.Any(method => method is { IsVirtual: true, IsNewSlot: false }
                                            && method.Name == member
                                            && method.Parameters.Count == parameters))
                return true;

            if (level.BaseType is not { } next || next.IsTypeOf("System", "Object")) return false;

            level = next as TypeDefinition;
            if (level is null) return true;
        }

        return true;
    }

    // An IComparable<T> over a base class counts too because the interface is contravariant.
    private static bool Implements(TypeSignature element, string contract)
    {
        List<TypeDefinition> chain = [];
        for (var level = (element as TypeDefOrRefSignature)?.Type as TypeDefinition;
             level is not null;
             level = level.BaseType as TypeDefinition)
            chain.Add(level);

        var variant = contract == "IComparable`1";
        foreach (var level in chain)
        foreach (var implementation in level.Interfaces)
            if (implementation.Interface is TypeSpecification
                {
                    Signature: GenericInstanceTypeSignature { TypeArguments: [var over] } generic
                }
                && generic.GenericType.IsTypeOf("System", contract)
                && (over.FullName == element.FullName
                    || (variant && chain.Any(type => over.FullName == type.ToTypeSignature().FullName))))
                return true;

        return false;
    }

    private static void FitOrder(TypeDefinition clone, TypeSignature element)
    {
        if (clone.Fields.FirstOrDefault(field => field.Name == "_comparison") is not { } stored
            || Declared(clone, "Text")?.CilMethodBody is not { } body)
            return;

        var kind = ImplementsComparable(element) ? "Generic" : "Object";
        var il = body.Instructions;
        il.Clear();
        var created = new CilInstructionLabel();
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, stored);
        il.Add(CilOpCodes.Brtrue, created);
        il.Add(CilOpCodes.Ldstr, $"System.Collections.Generic.{kind}Comparer`1[{RuntimeName(element)}]");
        il.Add(CilOpCodes.Ret);
        created.Instruction = il.Add(CilOpCodes.Ldstr, $"System.Collections.Generic.ComparisonComparer`1[{RuntimeName(element)}]");
        il.Add(CilOpCodes.Ret);
    }

    private void NameComparers()
    {
        if (!_templateClones.TryGetValue(OrderInterfaceName, out var open)) return;

        foreach (var (clone, made) in _byClone.ToList())
        {
            if (!ReferenceEquals(made.Open, _templateClones.GetValueOrDefault(ListName))
                || Declared(clone, "NameOf")?.CilMethodBody is not { } body
                || made.Arguments.FirstOrDefault() is not { } element)
                continue;

            var contract = _byClone.Where(pair => ReferenceEquals(pair.Value.Open, open)
                                                  && pair.Value.Arguments.FirstOrDefault() is { } held
                                                  && SignatureComparer.Default.Equals(held, element))
                .Select(pair => pair.Key).FirstOrDefault();
            if (contract is null) continue;

            List<(TypeDefinition Type, string? Text, MethodDefinition? Override)> named = [];
            foreach (var type in _module.GetAllTypes())
            {
                if (type.IsInterface || _templates.Contains(type) || type.GenericParameters.Count > 0) continue;

                _byClone.TryGetValue(type, out var cloned);
                if (cloned is not null && _templates.Contains(cloned.Open))
                {
                    if (ReferenceEquals(cloned.Open, _templateClones.GetValueOrDefault(ComparerName))
                        && cloned.Arguments.FirstOrDefault() is { } ordered
                        && SignatureComparer.Default.Equals(ordered, element)
                        && Declared(type, "Text") is { } text)
                        named.Add((type, null, text));

                    continue;
                }

                if (!ChainOf(type).Any(level => level.Interfaces.Any(one => ReferenceEquals(one.Interface, contract))))
                    continue;

                named.Add((type, cloned is null ? RuntimeName(type.ToTypeSignature()) : InstanceName(cloned),
                    TextOverride(type)));
            }

            WriteNames(body, named.OrderByDescending(entry => ChainOf(entry.Type).Count()).ToList());
        }
    }

    private string InstanceName(ClonedType made)
    {
        List<TypeSignature> arguments = [];
        for (var i = 0; i < made.Open.GenericParameters.Count; i++)
        {
            if (i >= made.Arguments.Count || made.Arguments[i] is not { } argument || !Nameable(argument))
                throw new NotSupportedException(
                    $"{made.Open.FullName} is a generic comparer over a struct this program declares and is made over "
                    + "a type this build rewrites. A sort failure could not name it as the framework does.");

            arguments.Add(argument);
        }

        return RuntimeName(new GenericInstanceTypeSignature(made.Open, false, [.. arguments]));
    }

    private bool Nameable(TypeSignature argument)
    {
        return argument switch
        {
            GenericInstanceTypeSignature generic => generic.TypeArguments.All(Nameable),
            TypeDefOrRefSignature { Type: TypeDefinition definition } => !_byClone.ContainsKey(definition),
            TypeSpecificationSignature wrapper => Nameable(wrapper.BaseType),
            _ => true
        };
    }

    private static MethodDefinition? TextOverride(TypeDefinition type)
    {
        return ChainOf(type).SelectMany(level => level.Methods)
            .FirstOrDefault(method => method.Name == "ToString" && method.IsVirtual
                                      && method.Signature is { ParameterTypes.Count: 0 });
    }

    private void WriteNames(CilMethodBody body, List<(TypeDefinition Type, string? Text, MethodDefinition? Override)> named)
    {
        var il = body.Instructions;
        il.Clear();
        CilInstructionLabel? next = null;
        foreach (var (type, text, result) in named)
        {
            var skip = new CilInstructionLabel();
            var first = il.Add(CilOpCodes.Ldarg_0);
            if (next is not null) next.Instruction = first;

            il.Add(CilOpCodes.Isinst, type);
            il.Add(CilOpCodes.Brfalse, skip);
            if (text is not null && result is null)
            {
                il.Add(CilOpCodes.Ldstr, text);
            }
            else
            {
                il.Add(CilOpCodes.Ldarg_0);
                il.Add(CilOpCodes.Castclass, type);
                il.Add(text is null ? CilOpCodes.Call : CilOpCodes.Callvirt, result!);
            }

            il.Add(CilOpCodes.Ret);
            next = skip;
        }

        var constructor = _module.DefaultImporter.ImportMethod(
            typeof(NotSupportedException).GetConstructor([typeof(string)])!);
        var end = il.Add(CilOpCodes.Ldstr, "The class of this comparer is not one the build named.");
        if (next is not null) next.Instruction = end;

        il.Add(CilOpCodes.Newobj, constructor);
        il.Add(CilOpCodes.Throw);
    }

    private bool IsOrderInterface(TypeDefinition clone)
    {
        return IsCloneOf(clone, OrderInterfaceName);
    }

    private static void ReturnTrue(TypeDefinition clone, string name)
    {
        if (Declared(clone, name)?.CilMethodBody is not { } body) return;

        body.Instructions.Clear();
        body.Instructions.Add(CilOpCodes.Ldc_I4_1);
        body.Instructions.Add(CilOpCodes.Ret);
    }

    // Clones are fitted before framework types are mapped and their comparer is still the framework's interface.
    private static bool TakesComparer(MethodDefinition method)
    {
        return method.Signature is { } signature
               && signature.ParameterTypes.Any(parameter => parameter is GenericInstanceTypeSignature generic
                                                            && generic.GenericType.FullName == ComparerInterfaceName);
    }

    private static void Forward(TypeDefinition clone, string name, string target, int count)
    {
        if (Declared(clone, name)?.CilMethodBody is not { } body || Declared(clone, target) is not { } plain) return;

        body.Instructions.Clear();
        body.Instructions.Add(CilOpCodes.Ldarg_1);
        if (count == 2) body.Instructions.Add(CilOpCodes.Ldarg_2);

        body.Instructions.Add(CilOpCodes.Call, plain);
        body.Instructions.Add(CilOpCodes.Ret);
    }

    private IMethodDescriptor? StandardFor(TypeSignature element)
    {
        if (_elements.IsStruct(element) || _elements.KindOf(element) == ElementKind.Class) return StandardOf(element);

        if (element is not (CorLibTypeSignature or TypeDefOrRefSignature { Type: TypeReference })) return null;

        var open = _module.DefaultImporter.ImportType(typeof(EqualityComparer<>));
        var returned = new GenericInstanceTypeSignature(open, false,
            [new GenericParameterSignature(GenericParameterType.Type, 0)]);
        var owner = new GenericInstanceTypeSignature(open, false, [element]).ToTypeDefOrRef();

        return new MemberReference(owner, "get_Default", MethodSignature.CreateStatic(returned));
    }

    private MethodDefinition? StandardOf(TypeSignature element)
    {
        var open = _templateClones[_elements.KindOf(element) == ElementKind.Class
            ? ClassEqualityComparerKey
            : EqualityComparerName];
        var generic = new GenericInstanceTypeSignature(open, false, [element]);

        return Instance(generic, open) is { } made ? Declared(made.Clone, "get_Default") : null;
    }

    private static bool Realizes(TypeDefinition type, TypeDefinition contract)
    {
        return type.Interfaces.Any(one => ReferenceEquals(one.Interface, contract));
    }

    // Explicit implementations have their own names and are matched by their implementation row.
    private static bool Fills(MethodDefinition method, MethodDefinition contract)
    {
        if (!method.IsVirtual
            || method.Signature is not { } actual
            || contract.Signature is not { } wanted
            || actual.ParameterTypes.Count != wanted.ParameterTypes.Count)
            return false;

        return method.Name == contract.Name
               || method.DeclaringType?.MethodImplementations.Any(row =>
                   ReferenceEquals(row.Body, method)
                   && SignatureComparer.Default.Equals(row.Declaration, contract)) == true;
    }
}
