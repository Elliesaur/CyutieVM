using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil;

namespace CyutieVM.Core.Front.Generics;

// Owned list or set members that take an interface are retargeted by argument type. A non array collection is copied
// into an array. A sequence typed only as an interface goes to the clone member that takes that interface.
internal sealed partial class ConstructedTypeCloner
{
    private enum Owner
    {
        None,
        List,
        Set,
        Queue,
        Stack,
        Dictionary
    }

    private enum Source
    {
        None,
        Array,
        List,
        Set,
        Queue,
        Stack,
        Keys,
        Values,
        Dictionary
    }

    private static readonly (Source Kind, string Framework)[] Sources =
    [
        (Source.List, ListName),
        (Source.Set, HashSetName),
        (Source.Queue, QueueName),
        (Source.Stack, StackName),
        (Source.Keys, KeysName),
        (Source.Values, ValuesName),
        (Source.Dictionary, DictionaryName)
    ];

    private static readonly (Owner Kind, string Framework)[] Owners =
    [
        (Owner.List, ListName),
        (Owner.Set, HashSetName),
        (Owner.Queue, QueueName),
        (Owner.Stack, StackName),
        (Owner.Dictionary, DictionaryName)
    ];

    private bool RetargetArguments(StackProducers stack, ref int at, ClonedType? made)
    {
        var call = stack.Body.Instructions[at];
        if (call.OpCode.Code is not (CilCode.Call or CilCode.Callvirt or CilCode.Newobj)
            || call.Operand is not MemberReference
            {
                Parent: TypeSpecification { Signature: GenericInstanceTypeSignature receiver },
                Signature: MethodSignature { ParameterTypes.Count: > 0 } signature
            } reference)
            return false;

        var owner = OwnerOf(receiver, made, out var clone);
        if (owner == Owner.None || clone is null) return false;

        var count = signature.ParameterTypes.Count;
        var last = signature.ParameterTypes[count - 1];
        if (IsSequence(last, owner))
            return RetargetSequence(stack, ref at, made, owner, clone, reference, signature, 0);

        if (owner == Owner.List && IsInterface(last, "IComparer`1"))
            return RetargetComparer(stack, ref at, made, clone, reference, signature);

        // A sequence followed by a dictionary or set comparer is retargeted by the sequence. The comparer is an owned
        // interface and binds by its type.
        return owner is Owner.Dictionary or Owner.Set && IsInterface(last, "IEqualityComparer`1") && count > 1
               && IsSequence(signature.ParameterTypes[count - 2], owner)
               && RetargetSequence(stack, ref at, made, owner, clone, reference, signature, 1);
    }

    private static bool IsSequence(TypeSignature type, Owner owner)
    {
        return IsInterface(type, "IEnumerable`1") || (owner == Owner.Dictionary && IsInterface(type, "IDictionary`2"));
    }

    private Owner OwnerOf(GenericInstanceTypeSignature receiver, ClonedType? made, out TypeDefinition? clone)
    {
        clone = null;
        if (Mapped(receiver, made) is not TypeDefOrRefSignature { Type: TypeDefinition mapped }
            || !_byClone.TryGetValue(mapped, out var cloned))
            return Owner.None;

        clone = mapped;
        foreach (var (kind, framework) in Owners)
            if (ReferenceEquals(cloned.Open, _templateClones.GetValueOrDefault(framework)))
                return kind;

        clone = null;

        return Owner.None;
    }

    private static bool IsInterface(TypeSignature type, string name)
    {
        return type is GenericInstanceTypeSignature generic && generic.GenericType.IsTypeOf("System.Collections.Generic", name);
    }

    private Source Classify(TypeSignature? type, out TypeDefinition? source)
    {
        source = null;
        if (type is SzArrayTypeSignature) return Source.Array;

        if (type is not TypeDefOrRefSignature { Type: TypeDefinition clone } || !_byClone.TryGetValue(clone, out var made))
            return Source.None;

        foreach (var (kind, framework) in Sources)
        {
            if (!ReferenceEquals(made.Open, _templateClones.GetValueOrDefault(framework))) continue;

            source = clone;
            return kind;
        }

        return Source.None;
    }

    private bool RetargetSequence(
        StackProducers stack, ref int at, ClonedType? made, Owner owner, TypeDefinition clone, MemberReference reference,
        MethodSignature signature, int trailing)
    {
        var body = stack.Body;
        var name = reference.Name?.ToString() ?? string.Empty;
        var count = signature.ParameterTypes.Count;
        var place = count - 1 - trailing;
        TypeDefinition? source;
        Source kind;
        if (stack.Find(at, trailing) is { OpCode.Code: CilCode.Ldnull })
        {
            // A null argument is routed by the parameter's type to an overload that throws the framework's exception.
            source = clone;
            kind = IsInterface(signature.ParameterTypes[place], "IDictionary`2") ? Source.Dictionary : Source.Array;
        }
        else
        {
            kind = Classify(ArgumentType(stack, at, made, trailing), out source);
        }

        if (kind == Source.None) return false;

        var construct = name == ".ctor";
        var sequence = kind is Source.Queue or Source.Stack;
        var direct = (owner == Owner.List && kind == Source.List && !construct) || (owner == Owner.Set && kind == Source.Set)
                     || (owner == Owner.Dictionary && kind == Source.Dictionary);

        MethodDefinition? target;
        if (direct)
            target = Overload(clone, name, count, place, parameter => parameter is TypeDefOrRefSignature { Type: TypeDefinition type }
                                                                      && ReferenceEquals(type, source));
        else if (sequence && construct && owner is Owner.List or Owner.Set)
            target = Overload(clone, "FromSequence", count, place, parameter => parameter is SzArrayTypeSignature);
        else
            target = Overload(clone, SequenceName(name, sequence), count, place, parameter => parameter is SzArrayTypeSignature);

        if (target is null) return false;

        var snapshot = kind != Source.Array && !direct ? Declared(source!, "Snapshot") : null;
        if (kind != Source.Array && !direct && snapshot is null) return false;

        var call = body.Instructions[at];
        var code = target.IsStatic ? CilOpCodes.Call : call.OpCode;
        if (snapshot is null)
        {
            call.ReplaceWith(code, target);

            return true;
        }

        var argument = construct || owner == Owner.List ? "collection" : "other";
        if (trailing == 0)
        {
            call.ReplaceWith(CilOpCodes.Ldstr, argument);
            body.Instructions.Insert(at + 1, new CilInstruction(CilOpCodes.Call, snapshot));
            body.Instructions.Insert(at + 2, new CilInstruction(code, target));
            at += 2;

            return true;
        }

        // The comparer on top of the stack waits in a local while the sequence below is copied to an array.
        var comparer = signature.ParameterTypes[count - 1];
        if (reference.Parent is TypeSpecification { Signature: { } declared }
            && (made is null ? declared : declared.InstantiateGenericTypes(made.Context)) is GenericInstanceTypeSignature receiver)
            comparer = comparer.InstantiateGenericTypes(GenericContext.FromType(receiver));

        var held = new CilLocalVariable(MapType(comparer));
        body.LocalVariables.Add(held);
        call.ReplaceWith(CilOpCodes.Stloc, held);
        body.Instructions.Insert(at + 1, new CilInstruction(CilOpCodes.Ldstr, argument));
        body.Instructions.Insert(at + 2, new CilInstruction(CilOpCodes.Call, snapshot));
        body.Instructions.Insert(at + 3, new CilInstruction(CilOpCodes.Ldloc, held));
        body.Instructions.Insert(at + 4, new CilInstruction(code, target));
        at += 4;

        return true;
    }

    private static string SequenceName(string name, bool sequence)
    {
        if (!sequence) return name;

        return name switch
        {
            "AddRange" => "AddSequence",
            "InsertRange" => "InsertSequence",
            "IntersectWith" => "IntersectWithSequence",
            _ => name
        };
    }

    private static MethodDefinition? Declared(TypeDefinition type, string name)
    {
        return type.Methods.FirstOrDefault(method => method.Name == name);
    }

    private static MethodDefinition? Overload(
        TypeDefinition type, string name, int count, int place, Func<TypeSignature, bool> accepts)
    {
        return type.Methods.FirstOrDefault(method => method.Name == name
                                                     && method.Signature is { } signature
                                                     && signature.ParameterTypes.Count == count
                                                     && accepts(signature.ParameterTypes[place]));
    }

    private bool RetargetComparer(
        StackProducers stack, ref int at, ClonedType? made, TypeDefinition clone, MemberReference reference,
        MethodSignature signature)
    {
        var body = stack.Body;
        var (ordered, plain, named) = (reference.Name?.ToString(), signature.ParameterTypes.Count) switch
        {
            ("Sort", 1) => ("SortWith", "SortDefaultWith", true),
            ("Sort", 3) => ("SortRange", "SortDefault", true),
            ("BinarySearch", 2) => ("SearchWith", "BinarySearch", false),
            ("BinarySearch", 4) => ("SearchRange", "SearchDefault", false),
            _ => (string.Empty, string.Empty, false)
        };
        if (ordered.Length == 0 || Declared(clone, ordered) is not { } orderedTarget
                                || Declared(clone, plain) is not { } plainTarget)
            return false;

        var call = body.Instructions[at];
        var code = call.OpCode;
        if (stack.Find(at, 0) is { OpCode.Code: CilCode.Ldnull })
        {
            at += EmitDefault(body, at, code, plainTarget, named, string.Empty);

            return true;
        }

        if (orderedTarget.Signature?.ParameterTypes.FirstOrDefault(parameter => IsDelegate(parameter, "Comparison`1"))
            is not GenericInstanceTypeSignature { TypeArguments.Count: 1 } delegateType
            || Declared(clone, "DefaultOrder") is not { } defaultOrder)
            return false;

        var argument = ArgumentType(stack, at, made);
        if (IsOrderClone(argument) && !IsDefaultComparer(stack.Find(at, 0))) return false;

        if (ComparerOf(argument, delegateType, defaultOrder) is not { } comparer) return false;

        at += comparer.Make is null
            ? EmitDefault(body, at, code, plainTarget, named, comparer.Text)
            : EmitOrdered(body, at, code, orderedTarget, named, comparer);

        return true;
    }

    private static int EmitDefault(
        CilMethodBody body, int at, CilOpCode callCode, MethodDefinition target, bool named, string text)
    {
        body.Instructions[at].ReplaceWith(CilOpCodes.Pop);
        var inserted = 0;
        if (named) body.Instructions.Insert(at + 1 + inserted++, new CilInstruction(CilOpCodes.Ldstr, text));

        body.Instructions.Insert(at + 1 + inserted++, new CilInstruction(callCode, target));

        return inserted;
    }

    private static bool IsDelegate(TypeSignature type, string name)
    {
        return type is GenericInstanceTypeSignature generic && generic.GenericType.IsTypeOf("System", name);
    }

    private sealed class ComparerInfo
    {
        public ComparerInfo(MethodDefinition? make, string text)
        {
            Make = make;
            Text = text;
        }

        public MethodDefinition? Make { get; }

        public string Text { get; }
    }

    private ComparerInfo? ComparerOf(TypeSignature? type, GenericInstanceTypeSignature delegateType, MethodDefinition defaultOrder)
    {
        if (type is not TypeDefOrRefSignature { Type: TypeDefinition comparer }) return null;

        var element = delegateType.TypeArguments[0];
        if (_byClone.TryGetValue(comparer, out var made))
        {
            if (!ReferenceEquals(made.Open, _templateClones.GetValueOrDefault(ComparerName))) return null;

            var kind = ImplementsComparable(element) ? "Generic" : "Object";

            return new ComparerInfo(null, $"System.Collections.Generic.{kind}Comparer`1[{RuntimeName(element)}]");
        }

        if (!ReferenceEquals(comparer.DeclaringModule, _module) || comparer.GenericParameters.Count > 0
            || comparer.IsValueType || !Implements(comparer, element) || !NeverDerived(comparer)
            || OverridesText(comparer))
            return null;

        return CompareOf(comparer, element) is { } own
            ? new ComparerInfo(AdapterFor(comparer, own, delegateType, defaultOrder), RuntimeName(comparer.ToTypeSignature()))
            : null;
    }

    private bool IsOrderClone(TypeSignature? type)
    {
        return type is TypeDefOrRefSignature { Type: TypeDefinition clone } && IsCloneOf(clone, ComparerName);
    }

    private static bool IsDefaultComparer(CilInstruction? producer)
    {
        return producer is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor { Name.Value: "get_Default" } };
    }

    private bool Implements(TypeDefinition comparer, TypeSignature element)
    {
        for (var type = comparer; type is not null; type = type.BaseType as TypeDefinition)
            foreach (var implementation in type.Interfaces)
                if (ComparesElement(implementation.Interface, element))
                    return true;

        return false;
    }

    private bool ComparesElement(ITypeDefOrRef? contract, TypeSignature element)
    {
        switch (contract)
        {
            case TypeDefinition clone when IsOrderInterface(clone):
                return _byClone[clone].Arguments.FirstOrDefault() is { } held
                       && SignatureComparer.Default.Equals(MapType(held), MapType(element));

            case TypeSpecification { Signature: GenericInstanceTypeSignature generic }:
                return generic.GenericType.IsTypeOf("System.Collections.Generic", "IComparer`1")
                       && generic.TypeArguments.Count == 1
                       && SignatureComparer.Default.Equals(generic.TypeArguments[0], element);

            default:
                return false;
        }
    }

    private static bool ImplementsComparable(TypeSignature element)
    {
        var definition = element switch
        {
            TypeDefOrRefSignature { Type: TypeDefinition type } => type,
            GenericInstanceTypeSignature { GenericType: TypeDefinition type } => type,
            _ => null
        };

        return definition?.Interfaces.Any(implementation => implementation.Interface is TypeSpecification
        {
            Signature: GenericInstanceTypeSignature generic
        } && generic.GenericType.IsTypeOf("System", "IComparable`1")) ?? false;
    }

    private bool NeverDerived(TypeDefinition comparer)
    {
        return comparer.IsSealed || !_module.GetAllTypes().Any(type => ReferenceEquals(type.BaseType, comparer));
    }

    private static bool OverridesText(TypeDefinition comparer)
    {
        for (var type = comparer; type is not null; type = type.BaseType as TypeDefinition)
            if (type.Methods.Any(method => method.Name == "ToString" && method.Signature is { ParameterTypes.Count: 0 }))
                return true;

        return false;
    }

    private MethodDefinition? CompareOf(TypeDefinition comparer, TypeSignature element)
    {
        for (var type = comparer; type is not null; type = type.BaseType as TypeDefinition)
        {
            foreach (var implementation in type.MethodImplementations)
                if (implementation.Declaration?.Name == "Compare" && implementation.Body is MethodDefinition body)
                    return body;

            var found = type.Methods.FirstOrDefault(method => method.Name == "Compare"
                                                              && method.Signature is { ParameterTypes.Count: 2 } signature
                                                              && SignatureComparer.Default.Equals(signature.ParameterTypes[0], element)
                                                              && SignatureComparer.Default.Equals(signature.ParameterTypes[1], element));
            if (found is not null) return found;
        }

        return null;
    }

    private MethodDefinition AdapterFor(
        TypeDefinition comparer, MethodDefinition compare, GenericInstanceTypeSignature delegateType,
        MethodDefinition defaultOrder)
    {
        if (_adapters.TryGetValue(compare, out var known)) return known;

        var target = comparer.ToTypeSignature();
        var name = $"ComparerAdapter_{++_serial}";
        while (!_taken.Add($".{name}")) name = $"ComparerAdapter_{++_serial}";

        var adapter = new TypeDefinition(
            null, name, TypeAttributes.Sealed | TypeAttributes.NotPublic, _module.DefaultImporter.ImportType(typeof(object)));
        var field = new FieldDefinition("_target", FieldAttributes.Private, new FieldSignature(target));
        adapter.Fields.Add(field);

        var constructor = new MethodDefinition(
            ".ctor",
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName
            | MethodAttributes.RuntimeSpecialName,
            MethodSignature.CreateInstance(_module.CorLibTypeFactory.Void, new TypeSignature[] { target }));
        constructor.CilMethodBody = new CilMethodBody();
        var build = constructor.CilMethodBody.Instructions;
        build.Add(CilOpCodes.Ldarg_0);
        build.Add(new CilInstruction(
            CilOpCodes.Call, _module.DefaultImporter.ImportMethod(typeof(object).GetConstructor(Type.EmptyTypes)!)));
        build.Add(CilOpCodes.Ldarg_0);
        build.Add(CilOpCodes.Ldarg_1);
        build.Add(new CilInstruction(CilOpCodes.Stfld, field));
        build.Add(CilOpCodes.Ret);
        adapter.Methods.Add(constructor);

        var signature = compare.Signature!;
        var forward = new MethodDefinition(
            "Compare",
            MethodAttributes.Public | MethodAttributes.HideBySig,
            MethodSignature.CreateInstance(signature.ReturnType, signature.ParameterTypes.ToArray()));
        forward.CilMethodBody = new CilMethodBody();
        var call = forward.CilMethodBody.Instructions;
        call.Add(CilOpCodes.Ldarg_0);
        call.Add(new CilInstruction(CilOpCodes.Ldfld, field));
        call.Add(CilOpCodes.Ldarg_1);
        call.Add(CilOpCodes.Ldarg_2);
        call.Add(new CilInstruction(CilOpCodes.Callvirt, compare));
        call.Add(CilOpCodes.Ret);
        adapter.Methods.Add(forward);

        var delegateConstructor = new MemberReference(
            Define(delegateType),
            ".ctor",
            MethodSignature.CreateInstance(
                _module.CorLibTypeFactory.Void,
                new TypeSignature[] { _module.CorLibTypeFactory.Object, _module.CorLibTypeFactory.IntPtr }));
        var make = new MethodDefinition(
            "Make",
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(delegateType, new TypeSignature[] { target }));
        make.CilMethodBody = new CilMethodBody();
        var factory = make.CilMethodBody.Instructions;
        var present = new CilInstructionLabel();
        factory.Add(CilOpCodes.Ldarg_0);
        factory.Add(new CilInstruction(CilOpCodes.Brtrue, present));
        factory.Add(CilOpCodes.Ldnull);
        factory.Add(new CilInstruction(CilOpCodes.Ldftn, defaultOrder));
        factory.Add(new CilInstruction(CilOpCodes.Newobj, delegateConstructor));
        factory.Add(CilOpCodes.Ret);
        present.Instruction = factory.Add(CilOpCodes.Ldarg_0);
        factory.Add(new CilInstruction(CilOpCodes.Newobj, constructor));
        factory.Add(new CilInstruction(CilOpCodes.Ldftn, forward));
        factory.Add(new CilInstruction(CilOpCodes.Newobj, delegateConstructor));
        factory.Add(CilOpCodes.Ret);
        adapter.Methods.Add(make);

        _module.TopLevelTypes.Add(adapter);
        if (adapter.MetadataToken.Rid == 0) _module.TokenAllocator.AssignNextAvailableToken(adapter);

        return _adapters[compare] = make;
    }

    private static int EmitOrdered(
        CilMethodBody body, int at, CilOpCode callCode, MethodDefinition ordered, bool named, ComparerInfo comparer)
    {
        body.Instructions[at].ReplaceWith(CilOpCodes.Call, comparer.Make);
        var inserted = 0;
        if (named) body.Instructions.Insert(at + 1 + inserted++, new CilInstruction(CilOpCodes.Ldstr, comparer.Text));

        body.Instructions.Insert(at + 1 + inserted++, new CilInstruction(callCode, ordered));

        return inserted;
    }

    private static string RuntimeName(TypeSignature type)
    {
        return type is GenericInstanceTypeSignature generic
            ? $"{generic.GenericType.FullName.Replace('/', '+')}[{string.Join(",", generic.TypeArguments.Select(RuntimeName))}]"
            : type.FullName.Replace('/', '+');
    }

    private bool ConvertAll(CilMethodBody body, int at, ClonedType? made)
    {
        var call = body.Instructions[at];
        if (call.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)
            || call.Operand is not MethodSpecification
            {
                Method: MemberReference
                {
                    Parent: TypeSpecification { Signature: GenericInstanceTypeSignature list }
                } reference,
                Signature.TypeArguments.Count: 1
            } specification
            || reference.Name != "ConvertAll")
            return false;

        if (OwnerOf(list, made, out _) != Owner.List || list.TypeArguments.Count != 1) return false;

        var input = Mapped(list.TypeArguments[0], made);
        var output = Mapped(specification.Signature!.TypeArguments[0], made);
        if (!Concrete(input) || !Concrete(output)) return false;

        var key = _elements.Places(output, ElementRole.Collection) ? ConverterKey : FrameworkConverterKey;
        var open = _templateClones[key];
        var generic = new GenericInstanceTypeSignature(open, false, [input, output]);
        if (Instance(generic, open) is not { } converter || Declared(converter.Clone, "Convert") is not { } method)
            return false;

        call.ReplaceWith(CilOpCodes.Call, method);

        return true;
    }
}
