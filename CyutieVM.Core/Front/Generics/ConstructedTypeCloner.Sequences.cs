using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Arrays;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Front.Generics;

// Handles sequence interfaces over program structs. Builds that could put an array or dictionary behind an owned
// interface are refused.
internal sealed partial class ConstructedTypeCloner
{
    private const string MoveNextName = "MoveNext";
    private const string DisposeName = "Dispose";
    private const string CurrentGetter = "get_Current";
    private const string CurrentIntoName = "CurrentInto";
    private const string ReportsCountName = "ReportsCount";
    private const string ItemGetter = "get_Item";
    private const string ItemIntoName = "ItemInto";
    private const string NonGenericEnumerator = "System.Collections.IEnumerator";
    private const string DisposableName = "System.IDisposable";

    // Only read only interfaces are listed. A writable one would need CopyTo over an array of arrays that cannot be
    // passed to the host.
    private static readonly string[] ListViewSlots = [EnumerableName, ReadOnlyCollectionName, ReadOnlyListName];

    // Set once a class of the program had the body of its non-generic Current replaced.
    private bool _stubbed;

    // The owned collections and walkers the program uses as a sequence interface.
    private readonly HashSet<TypeDefinition> _sequenced = new(ReferenceEqualityComparer.Instance);

    // Set once an array of a struct the program declares was wrapped to implement a sequence interface.
    private bool _wrapped;

    private MethodDefinition? SequenceCall(StackProducers stack, int at, ClonedType? made)
    {
        var call = stack.Body.Instructions[at];
        if (_templateClones.Count == 0
            || call.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)
            || call.Operand is not MemberReference
            {
                Signature: MethodSignature { HasThis: true, ParameterTypes.Count: 0 }
            } reference
            || reference.DeclaringType?.FullName is not { } owner)
            return null;

        var name = reference.Name?.ToString();
        if (!(owner == NonGenericEnumerator && name == MoveNextName) && !(owner == DisposableName && name == DisposeName))
            return null;

        return ArgumentType(stack, at, made) is TypeDefOrRefSignature { Type: TypeDefinition receiver }
               && IsEnumeratorInterface(receiver)
            ? Declared(receiver, name!)
            : null;
    }

    private void FindImplementors()
    {
        foreach (var type in _module.GetAllTypes())
            if (IsModuleType(type)
                && !type.IsInterface
                && !type.IsValueType
                && type.GenericParameters.Count > 0
                && type.Interfaces.Any(one => one.Interface is TypeSpecification
                                              {
                                                  Signature: GenericInstanceTypeSignature generic
                                              }
                                              && (IsOwnedContract(generic) || IsSequenceOfStruct(generic))))
                _implementors.Add(type);
    }

    // A library's published interface is left as it is because its callers bind to it.
    private bool IsOwnedContract(GenericInstanceTypeSignature generic)
    {
        return generic.GenericType is TypeDefinition { IsInterface: true } contract && IsClonedContract(contract);
    }

    private bool IsClonedContract(TypeDefinition contract)
    {
        return IsModuleType(contract) && !(_exported && contract.IsPublic);
    }

    private bool IsSequenceOfStruct(GenericInstanceTypeSignature generic)
    {
        return generic.GenericType is TypeReference reference
               && FrameworkName(reference) is ComparerInterfaceName or OrderInterfaceName or EnumerableName
                   or EnumeratorName or ReadOnlyCollectionName or ReadOnlyListName or ReadOnlySetName
               && generic.TypeArguments.Any(_elements.IsStruct);
    }

    private bool IsEnumeratorInterface(TypeDefinition clone)
    {
        return IsCloneOf(clone, EnumeratorName);
    }

    private bool IsSequenceInterface(TypeDefinition clone)
    {
        return IsCloneOf(clone, EnumerableName) || IsCloneOf(clone, EnumeratorName) || IsCloneOf(clone, OrderedName)
               || IsCloneOf(clone, GroupingName) || IsCloneOf(clone, LookupName) || IsReadOnlyInterface(clone)
               || IsCloneOf(clone, DictionaryInterfaceName) || IsCloneOf(clone, CollectionInterfaceName)
               || IsCloneOf(clone, ListInterfaceName);
    }

    private bool IsReadOnlyInterface(TypeDefinition clone)
    {
        return IsCloneOf(clone, ReadOnlyCollectionName) || IsCloneOf(clone, ReadOnlyListName)
               || IsCloneOf(clone, ReadOnlySetName) || IsCloneOf(clone, ReadOnlyDictionaryName);
    }

    private bool IsCollection(TypeDefinition clone)
    {
        return IsCloneOf(clone, ListName) || IsCloneOf(clone, HashSetName) || IsCloneOf(clone, QueueName)
               || IsCloneOf(clone, StackName) || IsCloneOf(clone, DictionaryName) || IsCloneOf(clone, KeysName)
               || IsCloneOf(clone, ValuesName) || IsCloneOf(clone, ArraySequenceKey);
    }

    // No body refers to these members before the interface calls are split. A used constructor therefore keeps every
    // member.
    private bool IsView(TypeDefinition clone)
    {
        return IsCloneOf(clone, ReadOnlyViewName) || IsCloneOf(clone, ListViewKey);
    }

    // These are reached only through interfaces and a used constructor keeps every member.
    private bool IsWalker(TypeDefinition clone)
    {
        return IsCloneOf(clone, ListWalkerKey) || IsCloneOf(clone, ListViewWalkerKey) || IsCloneOf(clone, SetWalkerKey)
               || IsCloneOf(clone, QueueWalkerKey)
               || IsCloneOf(clone, StackWalkerKey) || IsCloneOf(clone, DictionaryWalkerKey)
               || IsCloneOf(clone, KeysWalkerKey) || IsCloneOf(clone, ValuesWalkerKey)
               || IsCloneOf(clone, ArrayWalkerKey) || IsCloneOf(clone, FilterKey) || IsCloneOf(clone, FilterWalkerKey)
               || IsCloneOf(clone, WhileKey) || IsCloneOf(clone, WhileWalkerKey)
               || IsCloneOf(clone, PartitionKey) || IsCloneOf(clone, PartitionWalkerKey)
               || IsCloneOf(clone, DistinctKey) || IsCloneOf(clone, DistinctWalkerKey)
               || IsCloneOf(clone, DistinctByKey) || IsCloneOf(clone, DistinctByWalkerKey)
               || IsCloneOf(clone, ReverseKey) || IsCloneOf(clone, ReverseWalkerKey)
               || IsCloneOf(clone, RepeatKey) || IsCloneOf(clone, RepeatWalkerKey)
               || IsCloneOf(clone, ConcatKey) || IsCloneOf(clone, ConcatWalkerKey)
               || IsCloneOf(clone, SetFilterKey) || IsCloneOf(clone, SetFilterWalkerKey)
               || IsCloneOf(clone, CastKey) || IsCloneOf(clone, CastWalkerKey)
               || IsCloneOf(clone, InterfaceCollectionKey) || IsCloneOf(clone, InterfaceDictionaryKey)
               || IsCloneOf(clone, InterfaceReadOnlyListKey)
               || IsCloneOf(clone, InterfacePairWalkerKey)
               || IsCloneOf(clone, CovariantSequenceKey) || IsCloneOf(clone, CovariantWalkerKey)
               || IsCloneOf(clone, ForeignComparerKey) || IsCloneOf(clone, ForeignEqualityComparerKey)
               || IsCloneOf(clone, LiveArrayKey)
               || IsCloneOf(clone, GroupKey) || IsCloneOf(clone, GroupByKey) || IsCloneOf(clone, LookupKey)
               || IsCloneOf(clone, SelectKey) || IsCloneOf(clone, SelectWalkerKey)
               || IsCloneOf(clone, SelectManyKey) || IsCloneOf(clone, SelectManyWalkerKey)
               || IsCloneOf(clone, IndexedSelectKey) || IsCloneOf(clone, IndexedSelectWalkerKey)
               || IsCloneOf(clone, IndexedSelectManyKey) || IsCloneOf(clone, IndexedSelectManyWalkerKey)
               || IsCloneOf(clone, ForeignSelectKey) || IsCloneOf(clone, ForeignSelectManyKey)
               || IsCloneOf(clone, ForeignZipKey)
               || IsCloneOf(clone, ForeignSequenceKey) || IsCloneOf(clone, ForeignCollectionKey)
               || IsCloneOf(clone, ForeignEnumeratorKey) || IsCloneOf(clone, ForeignWalkerKey)
               || IsCloneOf(clone, OrderedKey) || IsCloneOf(clone, OrderLevelKey);
    }

    private bool IsSequenceInterface(TypeSignature? type)
    {
        return type is TypeDefOrRefSignature { Type: TypeDefinition clone } && IsSequenceInterface(clone);
    }

    // Matches the bridges and adapters between engine and framework collections along with their nested types.
    private bool IsHostFacing(TypeDefinition type)
    {
        var top = type;
        while (top.DeclaringType is { } outer) top = outer;

        return HostFacingKeys.Any(key => IsCloneOf(top, key));
    }

    private bool IsCloneOf(TypeDefinition clone, string framework)
    {
        return _byClone.TryGetValue(clone, out var made) && ReferenceEquals(made.Open, _templateClones.GetValueOrDefault(framework));
    }

    private void ReadCurrentThroughPointer()
    {
        if (_templateClones.Count == 0) return;

        foreach (var type in _module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            for (var at = 0; at < body.Instructions.Count; at++)
            {
                var read = body.Instructions[at];
                if (read.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)
                    || read.Operand is not MethodDefinition { DeclaringType: { } contract } getter
                    || getter.Name != CurrentGetter
                    || !IsEnumeratorInterface(contract)
                    || !TryFindCurrentInto(contract, out var into, out var element))
                    continue;

                var slot = new CilLocalVariable(element);
                body.LocalVariables.Add(slot);
                read.OpCode = CilOpCodes.Ldloca;
                read.Operand = slot;
                body.Instructions.Insert(at + 1, new CilInstruction(CilOpCodes.Callvirt, into));
                body.Instructions.Insert(at + 2, new CilInstruction(CilOpCodes.Ldloc, slot));
                at += 2;
            }
        }
    }

    private bool ReadItem(CilMethodBody body, ref int at, ClonedType? made)
    {
        var call = body.Instructions[at];
        if (_templateClones.Count == 0
            || call.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)
            || call.Operand is not MemberReference
            {
                Name.Value: ItemGetter, Parent: TypeSpecification { Signature: GenericInstanceTypeSignature receiver }
            }
            || !receiver.GenericType.IsTypeOf("System.Collections.Generic", "IReadOnlyList`1")
            || Mapped(receiver, made) is not TypeDefOrRefSignature { Type: TypeDefinition contract }
            || !IsCloneOf(contract, ReadOnlyListName)
            || Declared(contract, ItemIntoName) is not { Signature.ParameterTypes.Count: 2 } into
            || into.Signature!.ParameterTypes[1] is not ByReferenceTypeSignature reference)
            return false;

        var slot = new CilLocalVariable(reference.BaseType);
        body.LocalVariables.Add(slot);
        call.OpCode = CilOpCodes.Ldloca;
        call.Operand = slot;
        body.Instructions.Insert(at + 1, new CilInstruction(CilOpCodes.Callvirt, into));
        body.Instructions.Insert(at + 2, new CilInstruction(CilOpCodes.Ldloc, slot));
        at += 2;

        return true;
    }

    private void ShapeSequenceClasses()
    {
        if (_templateClones.Count == 0) return;

        foreach (var type in _module.GetAllTypes().ToList())
        {
            if (type.IsInterface || IsTemplateCode(type)) continue;

            var enumerator = type.Interfaces.Select(one => one.Interface).OfType<TypeDefinition>()
                .FirstOrDefault(IsEnumeratorInterface);
            if (enumerator is null) continue;

            foreach (var implementation in type.MethodImplementations.ToList())
            {
                if (implementation.Body is not MethodDefinition body
                    || implementation.Declaration is not { Name: { } name } declared
                    || declared.DeclaringType?.FullName is not { } owner)
                    continue;

                if (owner == NonGenericEnumerator && name == MoveNextName)
                    Implement(type, enumerator, MoveNextName, body);
                else if (owner == DisposableName && name == DisposeName)
                    Implement(type, enumerator, DisposeName, body);
                else if (owner == NonGenericEnumerator && name == CurrentGetter)
                    Stub(body);
            }

            AddCurrentInto(type, enumerator);
            AddReportsCount(type, enumerator);
        }
    }

    // A clone of a program generic class is not template code.
    private bool IsTemplateCode(TypeDefinition type)
    {
        return _templates.Contains(type) || (_byClone.TryGetValue(type, out var made) && _templates.Contains(made.Open));
    }

    private static bool TryFindCurrentInto(TypeDefinition contract, out MethodDefinition into, out TypeSignature element)
    {
        into = null!;
        element = null!;
        if (Declared(contract, CurrentIntoName) is not { Signature: { ParameterTypes.Count: 1 } signature } found
            || signature.ParameterTypes[0] is not ByReferenceTypeSignature reference)
            return false;

        into = found;
        element = reference.BaseType;

        return true;
    }

    private void AddCurrentInto(TypeDefinition type, TypeDefinition contract)
    {
        if (!TryFindCurrentInto(contract, out var declaration, out var element)) return;

        var getter = CurrentOf(type, contract)
                     ?? throw new NotSupportedException(
                         $"{type.FullName} implements an enumerator over a struct this program declares but no method "
                         + "of it or of a base class implements Current.");

        var into = new MethodDefinition(
            CurrentIntoName,
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.NewSlot | MethodAttributes.Virtual
            | MethodAttributes.Final,
            MethodSignature.CreateInstance(
                _module.CorLibTypeFactory.Void, new TypeSignature[] { new ByReferenceTypeSignature(element) }));
        var body = new CilMethodBody();
        into.CilMethodBody = body;
        var held = new CilLocalVariable(element);
        body.LocalVariables.Add(held);

        var il = body.Instructions;
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(getter.IsVirtual && !getter.IsFinal && getter.DeclaringType is { IsSealed: false }
            ? CilOpCodes.Callvirt
            : CilOpCodes.Call, getter);
        il.Add(CilOpCodes.Stloc, held);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Ldloc, held);
        il.Add(CilOpCodes.Stobj, element.ToTypeDefOrRef());
        il.Add(CilOpCodes.Ret);

        type.Methods.Add(into);
        type.MethodImplementations.Add(new MethodImplementation(declaration, into));
    }

    private void AddReportsCount(TypeDefinition type, TypeDefinition contract)
    {
        if (Declared(contract, ReportsCountName) is not { } declaration) return;

        var result = new MethodDefinition(
            ReportsCountName,
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.NewSlot | MethodAttributes.Virtual
            | MethodAttributes.Final,
            MethodSignature.CreateInstance(_module.CorLibTypeFactory.Boolean));
        result.CilMethodBody = new CilMethodBody();
        result.CilMethodBody.Instructions.Add(CilOpCodes.Ldc_I4_0);
        result.CilMethodBody.Instructions.Add(CilOpCodes.Ret);
        type.Methods.Add(result);
        type.MethodImplementations.Add(new MethodImplementation(declaration, result));
    }

    private static MethodDefinition? CurrentOf(TypeDefinition type, TypeDefinition contract)
    {
        for (var level = type; level is not null; level = level.BaseType as TypeDefinition)
        {
            foreach (var implementation in level.MethodImplementations)
                if (implementation.Declaration is { Name.Value: CurrentGetter, DeclaringType: TypeDefinition owner }
                    && ReferenceEquals(owner, contract)
                    && implementation.Body is MethodDefinition body)
                    return body;

            var named = level.Methods.FirstOrDefault(method => method.Name == CurrentGetter
                                                               && method.Signature is { HasThis: true, ParameterTypes.Count: 0 });
            if (named is not null) return named;
        }

        return null;
    }

    private static void Implement(TypeDefinition type, TypeDefinition contract, string name, MethodDefinition body)
    {
        if (Declared(contract, name) is { } declaration)
            type.MethodImplementations.Add(new MethodImplementation(declaration, body));
    }

    private void Stub(MethodDefinition method)
    {
        method.CilMethodBody = new CilMethodBody();
        method.CilMethodBody.Instructions.Add(CilOpCodes.Ldnull);
        method.CilMethodBody.Instructions.Add(CilOpCodes.Ret);
        _stubbed = true;
    }

    private void CheckSequences()
    {
        // Deferred queries over program arrays may need a live view even where no collection is rebuilt.
        if (!_byClone.Keys.Any(IsSequenceInterface) && !QueriesDeferred()) return;

        foreach (var type in _module.GetAllTypes())
            if (!type.IsInterface
                && !_byClone.ContainsKey(type)
                && !_templates.Contains(type)
                && type.Interfaces.Any(one => one.Interface is TypeDefinition contract && IsReadOnlyInterface(contract)))
                throw new NotSupportedException(
                    $"{type.FullName} implements IReadOnlyCollection, IReadOnlyList or IReadOnlyDictionary over a "
                    + "struct this program declares or IReadOnlyDictionary over arrays. Only the framework collections "
                    + "the build rebuilds can implement those.");

        foreach (var type in _module.GetAllTypes().Where(type => !IsSpecializedOpen(type)).ToList())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            var stack = LiftedBody.Of(body).Stack;
            OwnQueriedLocals(body, stack);
            for (var at = 0; at < body.Instructions.Count; at++)
                at += CheckSequence(method, stack, at);
        }

        if (_wrapped) CheckWrapped();
    }

    // Retypes a framework sequence local as the owned sequence if it only holds owned query results and its address is
    // never taken.
    private void OwnQueriedLocals(CilMethodBody body, StackProducers stack)
    {
        Dictionary<CilLocalVariable, bool> owned = new(ReferenceEqualityComparer.Instance);
        for (var at = 0; at < body.Instructions.Count; at++)
        {
            var instruction = body.Instructions[at];
            if (instruction is { OpCode.Code: CilCode.Ldloca or CilCode.Ldloca_S, Operand: CilLocalVariable taken })
                owned[taken] = false;
            else if (instruction.IsStloc() && instruction.GetLocalVariable(body.LocalVariables) is var local
                     && IsFrameworkSequence(local.VariableType)
                     && QueriedSequence(local.VariableType) is TypeDefOrRefSignature { Type: TypeDefinition sequence })
                owned[local] = owned.GetValueOrDefault(local, true) && IsOwnedResult(stack, at, sequence);
        }

        foreach (var (local, only) in owned)
            if (only)
                local.VariableType = QueriedSequence(local.VariableType);
    }

    private bool IsOwnedResult(StackProducers stack, int at, TypeDefinition sequence)
    {
        return stack.Find(at, 0) is { } producer
               && StackProducers.TypeOf(producer, stack.Body) is TypeDefOrRefSignature { Type: TypeDefinition clone }
               && _byClone.TryGetValue(clone, out var made)
               && _templates.Contains(made.Open)
               && !clone.IsValueType
               && (ReferenceEquals(clone, sequence)
                   || clone.Interfaces.Any(one => ReferenceEquals(one.Interface, sequence)));
    }

    private void CheckWrapped()
    {
        foreach (var type in _module.GetAllTypes())
        {
            if (_templates.Contains(type) || (_byClone.TryGetValue(type, out var made) && _templates.Contains(made.Open)))
                continue;

            foreach (var method in type.Methods)
            {
                if (method.CilMethodBody is not { } body) continue;

                var stack = LiftedBody.Of(body).Stack;
                for (var at = 0; at < body.Instructions.Count; at++)
                {
                    var instruction = body.Instructions[at];
                    if (instruction.OpCode.Code is CilCode.Castclass or CilCode.Isinst or CilCode.Unbox_Any
                        && instruction.Operand is TypeSpecification { Signature: SzArrayTypeSignature array }
                        && _elements.IsStruct(array.BaseType))
                        throw new NotSupportedException(
                            $"{method.FullName} tests or casts a value to an array of a struct this program declares "
                            + "in a program that holds such an array as a sequence. The sequence is not the array and "
                            + "the test would return a different result from the framework.");

                    if (instruction.OpCode.Code is CilCode.Ceq or CilCode.Beq or CilCode.Beq_S or CilCode.Bne_Un
                            or CilCode.Bne_Un_S
                        && ComparesSequences(stack, at))
                        throw new NotSupportedException(
                            $"{method.FullName} compares two references where one is a sequence over a struct this "
                            + "program declares in a program that holds an array of that struct as a sequence. The "
                            + "sequence is not the array and the comparison could return a different result from the "
                            + "framework.");
                }
            }
        }
    }

    private bool ComparesSequences(StackProducers stack, int at)
    {
        var left = stack.Find(at, 1);
        var right = stack.Find(at, 0);
        if (left is null || right is null || left.OpCode.Code == CilCode.Ldnull || right.OpCode.Code == CilCode.Ldnull)
            return false;

        return IsSequenceInterface(StackProducers.TypeOf(left, stack.Body))
               || IsSequenceInterface(StackProducers.TypeOf(right, stack.Body));
    }

    // The open body of a specialized definition never runs and is not checked. Its clones are checked instead.
    private bool IsSpecializedOpen(TypeDefinition type)
    {
        var top = type;
        while (top.DeclaringType is { } outer) top = outer;

        return top.GenericParameters.Count > 0 && _opens.Contains(top);
    }

    private int CheckSequence(MethodDefinition method, StackProducers stack, int at)
    {
        var body = stack.Body;
        var instruction = body.Instructions[at];
        var shift = 0;
        OwnCast(stack, at);
        switch (instruction.OpCode.Code)
        {
            // The cast also accepts a host list through the framework's interface.
            case CilCode.Castclass or CilCode.Unbox_Any when instruction.Operand is TypeDefinition list
                                                             && IsCloneOf(list, ReadOnlyListName)
                                                             && ReadOnlyListCastOf(_byClone[list].Arguments[0]) is
                                                                 { } cast:
                instruction.Become(CilOpCodes.Call, cast);
                break;

            case CilCode.Castclass or CilCode.Isinst or CilCode.Unbox_Any when instruction.Operand is TypeDefinition target
                                                                                && IsSequenceInterface(target):
                throw new NotSupportedException(
                    $"{method.FullName} tests or casts a value to a sequence over a struct this program declares. A "
                    + "framework collection of that struct is rebuilt as a type that implements no sequence interface "
                    + "and the test would return a different result.");

            case CilCode.Call or CilCode.Callvirt when _stubbed
                                                      && instruction.Operand is MemberReference { Name.Value: CurrentGetter } current
                                                      && current.DeclaringType?.IsTypeOf("System.Collections", "IEnumerator") == true:
                throw new NotSupportedException(
                    $"{method.FullName} reads the non-generic Current of an enumerator. That is not built for this "
                    + "program's enumerator over a struct it declares because it would box the struct.");

            case CilCode.Call or CilCode.Callvirt or CilCode.Newobj when instruction.Operand is IMethodDescriptor
            {
                Signature: { } signature
            } called:
                // A receiver of an owned sequence interface is treated as a store into it to view an array as the owned
                // sequence.
                if (signature.HasThis && instruction.OpCode.Code != CilCode.Newobj
                                      && called is MethodDefinition { DeclaringType: { IsInterface: true } contract }
                                      && IsSequenceInterface(contract))
                    shift += Require(method, stack, at, signature.ParameterTypes.Count, contract.ToTypeSignature());
                // A receiver of a framework sequence interface is converted like an argument of that type.
                else if (signature.HasThis && instruction.OpCode.Code != CilCode.Newobj
                                           && (called.DeclaringType as ITypeDefOrRef)?.ToTypeSignature(false) is
                                               { } receiver
                                           && IsFrameworkSequence(receiver))
                    shift += HandFramework(method, stack, at, signature.ParameterTypes.Count, receiver);

                var generics = GenericContext.FromMethod(called);
                for (var place = 0; place < signature.ParameterTypes.Count; place++)
                {
                    var depth = signature.ParameterTypes.Count - 1 - place;
                    var slot = signature.ParameterTypes[place].InstantiateGenericTypes(generics);
                    if (IsSequenceInterface(signature.ParameterTypes[place]))
                        shift += Require(method, stack, at + shift, depth, signature.ParameterTypes[place]);
                    else if (IsFrameworkSequence(slot))
                        shift += HandLiveArray(stack, at + shift, depth, slot, called)
                                 ?? HandFramework(method, stack, at + shift, depth, slot);
                    else
                        shift += HandComparer(stack, at + shift, depth, slot);
                }

                shift += Adopt(method, body, at + shift);
                break;

            case CilCode.Ret when method.Signature is { } returning && IsSequenceInterface(returning.ReturnType):
                shift = Require(method, stack, at, 0, returning.ReturnType);
                break;

            case CilCode.Ret when method.Signature is { } returning && IsFrameworkSequence(returning.ReturnType):
                shift = HandFramework(method, stack, at, 0, returning.ReturnType);
                break;

            case CilCode.Stfld or CilCode.Stsfld when instruction.Operand is IFieldDescriptor { Signature: { } field }
                                                      && IsSequenceInterface(field.FieldType):
                shift = Require(method, stack, at, 0, field.FieldType);
                break;

            case CilCode.Stfld or CilCode.Stsfld when instruction.Operand is IFieldDescriptor { Signature: { } field }
                                                      && IsFrameworkSequence(field.FieldType):
                shift = HandFramework(method, stack, at, 0, field.FieldType);
                break;

            case CilCode.Stelem_Ref when stack.Find(at, 2) is { } array
                                         && StackProducers.TypeOf(array, body) is SzArrayTypeSignature elements
                                         && IsSequenceInterface(elements.BaseType):
                shift = Require(method, stack, at, 0, elements.BaseType);
                break;

            default:
                if (instruction.IsStloc())
                {
                    var local = instruction.GetLocalVariable(body.LocalVariables);
                    if (IsSequenceInterface(local.VariableType))
                    {
                        shift = Require(method, stack, at, 0, local.VariableType);
                    }
                    else if (IsFrameworkSequence(local.VariableType))
                    {
                        shift = HandFramework(method, stack, at, 0, local.VariableType);
                    }
                }
                else if (instruction.IsStarg() && instruction.Operand is Parameter parameter)
                {
                    if (IsSequenceInterface(parameter.ParameterType))
                        shift = Require(method, stack, at, 0, parameter.ParameterType);
                    else if (IsFrameworkSequence(parameter.ParameterType))
                        shift = HandFramework(method, stack, at, 0, parameter.ParameterType);
                }

                break;
        }

        return shift;
    }

    private static bool IsFrameworkSequence(TypeSignature? type)
    {
        return type switch
        {
            GenericInstanceTypeSignature { GenericType: TypeReference reference } => reference.Namespace == "System.Collections.Generic"
                && reference.Name?.ToString() is "IEnumerable`1" or "IEnumerator`1" or "ICollection`1" or "IList`1"
                    or "IReadOnlyCollection`1" or "IReadOnlyList`1" or "IReadOnlyDictionary`2" or "IDictionary`2"
                    or "ISet`1",
            TypeDefOrRefSignature { Type: TypeReference reference } => reference.Namespace == "System.Collections"
                && reference.Name?.ToString() is "IEnumerable" or "IEnumerator" or "ICollection" or "IList",
            _ => false
        };
    }

    // Copies a framework result such as the list from ToList into the rebuilt collection. Returns the number of
    // instructions inserted.
    private int Adopt(MethodDefinition method, CilMethodBody body, int at)
    {
        if (body.Instructions[at].Operand is not IMethodDescriptor called
            || method.DeclaringType is not { } declaring
            || _templates.Contains(declaring)
            || (_byClone.TryGetValue(declaring, out var cloned) && _templates.Contains(cloned.Open))
            || OwnDefinitions.FindMethod(called) is not null
            || called.Signature?.ReturnType is not { } returned
            || (body.Instructions[at].OpCode.Code == CilCode.Newobj
                ? (called.DeclaringType as ITypeDefOrRef)?.ToTypeSignature(false)
                : returned) is not { } result)
            return 0;

        // A newobj result is not instantiated because the constructed type already has the caller's arguments.
        var context = new GenericContext(
            (called.DeclaringType as TypeSpecification)?.Signature as GenericInstanceTypeSignature,
            (called as MethodSpecification)?.Signature);
        var made = body.Instructions[at].OpCode.Code == CilCode.Newobj;
        var read = made ? result : result.InstantiateGenericTypes(context);
        if ((!made && !Instantiable(result, context))
            || read is not GenericInstanceTypeSignature framework
            || GenericMentions.In(framework)
            || MapType(framework) is not TypeDefOrRefSignature { Type: TypeDefinition clone })
            return 0;

        // A rebuilt class that cannot copy the framework's result would read a host object as its own. An interface
        // result is converted where it is stored.
        if (!(IsCollection(clone) || IsView(clone)))
            return clone is { IsInterface: false, IsValueType: false }
                ? throw new NotSupportedException(
                    $"{called.FullName} returns a {framework.FullName} to {method.FullName} but this build rebuilds "
                    + "that type as a class of its own that cannot take the framework's in.")
                : 0;

        var element = framework.TypeArguments is [var single] ? single : null;
        var walked = element is null
            ? null
            : clone.Methods.FirstOrDefault(constructor => constructor is
                  {
                      IsConstructor: true, IsStatic: false,
                      Signature.ParameterTypes: [GenericInstanceTypeSignature { TypeArguments: [var taken] } sequence]
                  }
                  && FrameworkName(sequence.GenericType) == EnumerableName
                  && SignatureComparer.Default.Equals(taken, element));
        if (walked is not null)
        {
            body.Instructions.Insert(at + 1, new CilInstruction(CilOpCodes.Newobj, walked));
            return 1;
        }

        // For program objects the framework result is walked through its interface and each object is read back through
        // its holder.
        var owned = element is not null && WalkedElementOf(framework) is not null
            ? clone.Methods.FirstOrDefault(constructor => constructor is
                  {
                      IsConstructor: true, IsStatic: false,
                      Signature.ParameterTypes: [TypeDefOrRefSignature { Type: TypeDefinition taken }]
                  }
                  && IsSequenceInterface(taken))
            : null;
        if (element is null || owned is null || InterfaceSequenceOf(element) is not { } of)
            throw new NotSupportedException(
                $"{called.FullName} returns a {framework.FullName} to {method.FullName} but the collection this build "
                + "rebuilds in its place cannot take the framework's in.");

        body.Instructions.Insert(at + 1, new CilInstruction(CilOpCodes.Call, of));
        body.Instructions.Insert(at + 2, new CilInstruction(CilOpCodes.Newobj, owned));
        return 2;
    }

    private static bool Instantiable(TypeSignature signature, GenericContext context)
    {
        return signature switch
        {
            GenericParameterSignature { ParameterType: GenericParameterType.Type } parameter =>
                context.Type is { } type && parameter.Index < type.TypeArguments.Count,
            GenericParameterSignature parameter =>
                context.Method is { } called && parameter.Index < called.TypeArguments.Count,
            GenericInstanceTypeSignature generic => generic.TypeArguments.All(argument => Instantiable(argument, context)),
            TypeSpecificationSignature wrapper => Instantiable(wrapper.BaseType, context),
            _ => true
        };
    }

    // Returns the number of instructions inserted before the store. Anything it cannot pass to the framework is
    // refused.
    private int HandFramework(MethodDefinition method, StackProducers stack, int at, int depth, TypeSignature slot)
    {
        if (stack.Find(at, depth) is not { } producer
            || StackProducers.TypeOf(producer, stack.Body) is not TypeDefOrRefSignature { Type: TypeDefinition clone }
            || !_byClone.TryGetValue(clone, out var made)
            || !_templates.Contains(made.Open)
            || clone.IsValueType
            || clone.Interfaces.Any(one => one.Interface?.FullName == slot.FullName))
            return 0;

        if ((ForeignSequenceOf(clone, slot) ?? ForeignCollectionOf(clone, slot) ?? ForeignEnumeratorOf(clone, slot)
                ?? ListViewOf(clone, slot)) is { } of
            && stack.Consumers(producer) is [{ Instruction: var consumer }]
            && consumer == stack.Body.Instructions[at])
        {
            stack.Body.Instructions.Insert(stack.Body.Instructions.IndexOf(producer) + 1,
                new CilInstruction(CilOpCodes.Call, of));
            _sequenced.Add(clone);
            _wrapped = true;

            return 1;
        }

        throw new NotSupportedException(
            $"{method.FullName} stores a list, set, queue, stack, dictionary or one of its views over a struct this "
            + "program declares or over arrays into a place typed as a framework sequence. The rebuilt collection "
            + "implements no framework interface and the framework walking it would be passed the engine's own "
            + $"elements. The store is `{stack.Body.Instructions[at]}` into a {slot.FullName}.");
    }

    // Sequences of arrays have none because nothing copies an array out. Only program classes get the non-generic
    // interface because it takes boxed elements.
    private MethodDefinition? ForeignSequenceOf(TypeDefinition clone, TypeSignature slot)
    {
        var held = HeldElements(clone);
        var element = slot switch
        {
            GenericInstanceTypeSignature { TypeArguments: [var argument] } framework
                when FrameworkName(framework.GenericType) == EnumerableName => argument,
            TypeDefOrRefSignature { Type: TypeReference reference }
                when reference.IsTypeOf("System.Collections", "IEnumerable") =>
                held.FirstOrDefault(one => _elements.KindOf(one) == ElementKind.Class),
            _ => null
        };
        if (element is null or SzArrayTypeSignature
            || !held.Any(one => SignatureComparer.Default.Equals(one, element))
            || !_templateClones.TryGetValue(ForeignSequenceKey, out var open))
            return null;

        var rebuilt = new GenericInstanceTypeSignature(open, false, [element]);

        return Wanted(rebuilt, out var wanted) && Instance(rebuilt, wanted) is { } made
            ? Declared(made.Clone, "Of")
            : null;
    }

    private List<TypeSignature> HeldElements(TypeDefinition clone)
    {
        return
        [
            .. SequenceContracts(clone)
                .Where(IsSequenceInterface)
                .Select(contract => _byClone.TryGetValue(contract, out var owned)
                    ? owned.Arguments.FirstOrDefault()
                    : null)
                .OfType<TypeSignature>()
        ];
    }

    // OfType and Cast only have the result element as type argument. Over an owned sequence or class array they are
    // retargeted by the source's element type.
    private void OwnCast(StackProducers stack, int at)
    {
        var call = stack.Body.Instructions[at];
        if (call.OpCode.Code != CilCode.Call
            || call.Operand is not MethodSpecification
            {
                Method: MemberReference { Name: { } name } method, Signature.TypeArguments: [var result]
            }
            || method.DeclaringType?.IsTypeOf("System.Linq", "Enumerable") != true
            || name.Value is not ("OfType" or "Cast")
            || !_elements.Places(result, ElementRole.Sequence)
            || stack.Find(at, 0) is not { } producer
            || ClassElementOf(StackProducers.TypeOf(producer, stack.Body)) is not { } source
            || !_templateClones.TryGetValue(CastsKey, out var open))
            return;

        var rebuilt = new GenericInstanceTypeSignature(open, false, [source, result]);
        if (Wanted(rebuilt, out var wanted)
            && Instance(rebuilt, wanted) is { } made
            && Declared(made.Clone, name.Value) is { } owned)
            call.Operand = owned;
    }

    private TypeSignature? ClassElementOf(TypeSignature? source)
    {
        IEnumerable<TypeSignature> held = source switch
        {
            SzArrayTypeSignature array => [array.BaseType],
            TypeDefOrRefSignature { Type: TypeDefinition clone } => HeldElements(clone),
            _ => []
        };

        return held.FirstOrDefault(element => _elements.KindOf(element) == ElementKind.Class);
    }

    private MethodDefinition? ForeignCollectionOf(TypeDefinition clone, TypeSignature slot)
    {
        if (slot is not GenericInstanceTypeSignature { TypeArguments: [var element] } framework
            || element is SzArrayTypeSignature
            || FrameworkName(framework.GenericType) != CollectionInterfaceName
            || !SequenceContracts(clone).Any(contract =>
                IsCloneOf(contract, CollectionInterfaceName)
                && _byClone.TryGetValue(contract, out var owned)
                && owned.Arguments.FirstOrDefault() is { } held
                && SignatureComparer.Default.Equals(held, element))
            || !_templateClones.TryGetValue(ForeignCollectionKey, out var open))
            return null;

        var rebuilt = new GenericInstanceTypeSignature(open, false, [element]);

        return Wanted(rebuilt, out var wanted) && Instance(rebuilt, wanted) is { } made
            ? Declared(made.Clone, "Of")
            : null;
    }

    private MethodDefinition? ForeignEnumeratorOf(TypeDefinition clone, TypeSignature slot)
    {
        if (!IsEnumeratorInterface(clone)
            || !_byClone.TryGetValue(clone, out var owned)
            || owned.Arguments.FirstOrDefault() is not { } element
            || element is SzArrayTypeSignature)
            return null;

        var key = slot switch
        {
            GenericInstanceTypeSignature { TypeArguments: [var walked] } framework
                when FrameworkName(framework.GenericType) == EnumeratorName
                     && SignatureComparer.Default.Equals(walked, element) => ForeignEnumeratorKey,
            TypeDefOrRefSignature { Type: { } plain } when plain.IsTypeOf("System.Collections", "IEnumerator") =>
                ForeignWalkerKey,
            _ => null
        };
        if (key is null || !_templateClones.TryGetValue(key, out var open)) return null;

        var rebuilt = new GenericInstanceTypeSignature(open, false, [element]);

        return Wanted(rebuilt, out var wanted) && Instance(rebuilt, wanted) is { } made
            ? Declared(made.Clone, "Of")
            : null;
    }

    private static IEnumerable<TypeDefinition> SequenceContracts(TypeDefinition clone)
    {
        var implemented = ChainOf(clone).SelectMany(level => level.Interfaces)
            .Select(one => one.Interface).OfType<TypeDefinition>();

        return clone.IsInterface ? implemented.Prepend(clone) : implemented;
    }

    // Walking the view on the host would pass it engine arrays and the lowering refuses that.
    private MethodDefinition? ListViewOf(TypeDefinition clone, TypeSignature slot)
    {
        if (slot is not GenericInstanceTypeSignature { TypeArguments: [SzArrayTypeSignature element] } framework
            || !ListViewSlots.Contains(FrameworkName(framework.GenericType))
            || !IsCloneOf(clone, ListName)
            || !SignatureComparer.Default.Equals(_byClone[clone].Arguments[0], element)
            || !_templateClones.TryGetValue(ListViewKey, out var open))
            return null;

        var rebuilt = new GenericInstanceTypeSignature(open, false, [element]);

        return Wanted(rebuilt, out var wanted) && Instance(rebuilt, wanted) is { } made
            ? Declared(made.Clone, "Of")
            : null;
    }

    // Wraps every value not proven owned where it is made including both sides of a ??. Returns the number of
    // instructions inserted before the store.
    private int Require(MethodDefinition method, StackProducers stack, int at, int depth, TypeSignature slot)
    {
        var store = stack.Body.Instructions[at];
        var sources = stack.Sources(store, depth);
        var unshown = sources?.Where(source => !IsShownOwned(stack, source)).ToList();
        unshown?.RemoveAll(source => UnboxWalker(stack, source));
        if (unshown is [])
        {
            Note(stack, sources!);

            return sources!.Count > 0 && Covary(stack, sources, store, depth, slot) ? 1 : 0;
        }

        // Code run by the CLR holds no engine arrays and keeps the framework's query.
        if (_kept.Contains(method) && HandBack(store)) return 0;
        if (unshown is { Count: > 0 }
            && unshown.All(source => Wrap(stack, source, store, depth) || WrapInterface(stack, source, store)
                                     || WrapForeign(stack, source, store, slot)))
            return unshown.Count;

        throw new NotSupportedException(
            $"{method.FullName} stores a value into a sequence the engine owns over a struct this program declares or "
            + "over arrays. The value must be a class of the program, a collection the build rebuilds, an array of "
            + "that struct made in the same expression or a value typed as one of the framework's sequences of arrays "
            + $"or a read only view of them. The store is `{store}`.");
    }

    private bool Wrap(StackProducers stack, CilInstruction producer, CilInstruction store, int depth)
    {
        var body = stack.Body;
        if (stack.TypeOf(producer) is not SzArrayTypeSignature { BaseType: { } element }
            || !_elements.Places(element, ElementRole.Collection)
            || !_templateClones.TryGetValue(ArraySequenceKey, out var open))
            return false;

        var start = body.Instructions.IndexOf(producer);
        // An array that is read is viewed at once and a new one after it is filled. Where the store takes the top copy
        // of a dup only that copy is viewed.
        var readWhole = IsRead(producer) && stack.Consumers(producer) is [{ Instruction: var consumer }]
                                         && consumer == store;
        var place = readWhole ? start + 1 : FilledPlace(stack, producer, start, body.Instructions.IndexOf(store));
        if (place is { } filled && !readWhole && stack.SoleUpperCopy(store, depth) is { } duplicate
            && body.Instructions.IndexOf(duplicate) is var copied && copied + 1 >= filled)
            place = copied + 1;
        if (place is null) return false;

        var rebuilt = new GenericInstanceTypeSignature(open, false, [element]);
        if (!Wanted(rebuilt, out var wanted)
            || Instance(rebuilt, wanted) is not { } made
            || Declared(made.Clone, "Of") is not { } of)
            return false;

        body.Instructions.Insert(place.Value, new CilInstruction(CilOpCodes.Call, of));
        _sequenced.Add(made.Clone);
        _wrapped = true;

        return true;
    }

    // A deferred query would miss later writes through a copy. Only a mutable array needs a live view.
    private int? HandLiveArray(StackProducers stack, int at, int depth, TypeSignature slot, IMethodDescriptor called)
    {
        if (!IsDeferredQuery(called)
            || slot is not GenericInstanceTypeSignature { TypeArguments: [var element] } framework
            || FrameworkName(framework.GenericType) != EnumerableName
            || element is SzArrayTypeSignature
            || _elements.Places(element, ElementRole.Collection)
            || stack.Find(at, depth) is not { } producer
            || stack.TypeOf(producer) is not SzArrayTypeSignature { BaseType: var held }
            || !SignatureComparer.Default.Equals(held, element)
            || stack.Consumers(producer) is not [{ Instruction: var consumer }]
            || consumer != stack.Body.Instructions[at]
            || !ArrayChanges.MayChange(stack, producer, consumer))
            return null;

        if (_templateClones.Count == 0) CloneTemplates();
        if (!_templateClones.TryGetValue(LiveArrayKey, out var open)) return null;

        var rebuilt = new GenericInstanceTypeSignature(open, false, [element]);
        if (!Wanted(rebuilt, out var wanted)
            || Instance(rebuilt, wanted) is not { } made
            || Declared(made.Clone, "Of") is not { } of)
            return null;

        stack.Body.Instructions.Insert(stack.Body.Instructions.IndexOf(producer) + 1,
            new CilInstruction(CilOpCodes.Call, of));

        return 1;
    }

    private bool QueriesDeferred()
    {
        return _module.GetAllTypes().SelectMany(type => type.Methods)
            .Select(method => method.CilMethodBody)
            .OfType<CilMethodBody>()
            .Any(body => body.Instructions.Any(instruction =>
                instruction is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor called }
                && IsDeferredQuery(called)));
    }

    private static bool IsDeferredQuery(IMethodDescriptor called)
    {
        return called.DeclaringType?.IsTypeOf("System.Linq", "Enumerable") == true
               && called.Signature?.ReturnType is GenericInstanceTypeSignature { GenericType: { } returned }
               && returned.Name?.ToString() is "IEnumerable`1" or "IOrderedEnumerable`1";
    }

    // Walks a sequence of arrays or program objects or a read only view through its interface. Each split call goes to
    // the program class it reaches or to the host.
    private bool WrapInterface(StackProducers stack, CilInstruction producer, CilInstruction store)
    {
        var body = stack.Body;
        var produced = stack.TypeOf(producer);
        if (WalkedElementOf(produced) is not { } element
            || stack.Consumers(producer) is not [{ Instruction: var consumer }]
            || consumer != store
            || (IsFrameworkEnumerator(produced) ? InterfaceWalkerOf(element) : InterfaceSequenceOf(element)) is not
                { } adapter)
            return false;

        var wrap = adapter.IsConstructor
            ? new CilInstruction(CilOpCodes.Newobj, adapter)
            : new CilInstruction(CilOpCodes.Call, adapter);
        body.Instructions.Insert(body.Instructions.IndexOf(producer) + 1, wrap);

        return true;
    }

    private static bool IsFrameworkEnumerator(TypeSignature? type)
    {
        return type is GenericInstanceTypeSignature { GenericType: TypeReference open }
               && FrameworkName(open) == EnumeratorName;
    }

    private MethodDefinition? ReadOnlyListCastOf(TypeSignature element)
    {
        if (!_templateClones.TryGetValue(InterfaceReadOnlyListKey, out var open)) return null;

        var rebuilt = new GenericInstanceTypeSignature(open, false, [element]);

        return Wanted(rebuilt, out var wanted) && Instance(rebuilt, wanted) is { } made
            ? Declared(made.Clone, "Cast")
            : null;
    }

    private MethodDefinition? InterfaceWalkerOf(TypeSignature element)
    {
        if (!_templateClones.TryGetValue(InterfaceWalkerKey, out var open)) return null;

        var rebuilt = new GenericInstanceTypeSignature(open, false, [element]);

        return Wanted(rebuilt, out var wanted) && Instance(rebuilt, wanted) is { } made
            ? made.Clone.Methods.FirstOrDefault(method => method is { IsConstructor: true, IsStatic: false })
            : null;
    }

    private MethodDefinition? InterfaceSequenceOf(TypeSignature element)
    {
        if (!_templateClones.TryGetValue(InterfaceSequenceKey, out var open)) return null;

        var rebuilt = new GenericInstanceTypeSignature(open, false, [element]);
        if (!Wanted(rebuilt, out var wanted)
            || Instance(rebuilt, wanted) is not { } made
            || Declared(made.Clone, "Of") is not { } of)
            return null;

        _sequenced.Add(made.Clone);

        return of;
    }

    // Returns the array or program class element of a framework sequence or of a framework collection with no owned
    // template.
    private TypeSignature? WalkedElementOf(TypeSignature? type)
    {
        return type switch
        {
            GenericInstanceTypeSignature { TypeArguments: [var element] } framework
                when IsFrameworkSequence(framework) => Walkable(element),
            GenericInstanceTypeSignature { GenericType: TypeReference } collection
                when ImplementedContractOf(collection, EnumerableName) is { TypeArguments: [var element] }
                => Walkable(element),
            TypeDefOrRefSignature { Type: TypeDefinition view } when IsView(view) => _byClone[view].Arguments[0],
            _ => null
        };

        TypeSignature? Walkable(TypeSignature element)
        {
            return element is SzArrayTypeSignature || _elements.KindOf(element) == ElementKind.Class ? element : null;
        }
    }

    // A boxed enumerator from the collection's GetEnumerator becomes a direct call that returns the walker.
    private bool UnboxWalker(StackProducers stack, CilInstruction source)
    {
        if (source is not { OpCode.Code: CilCode.Box, Operand: TypeDefinition enumerator }
            || !_byClone.ContainsKey(enumerator)
            || stack.Find(source, 0) is not { Operand: MethodDefinition { Name.Value: "GetEnumerator" } } call
            || call.Operand is not MethodDefinition { DeclaringType: { } collection }
            || stack.Consumers(call) is not [{ Instruction: var consumer }]
            || consumer != source
            || collection.MethodImplementations
                    .Where(implementation => implementation.Declaration is MethodDefinition
                                             {
                                                 Name.Value: "GetEnumerator", DeclaringType: { } contract
                                             }
                                             && IsCloneOf(contract, EnumerableName))
                    .Select(implementation => implementation.Body)
                    .FirstOrDefault() is not MethodDefinition walker)
            return false;

        call.Become(CilOpCodes.Call, walker);
        source.Become(CilOpCodes.Nop, null);

        return true;
    }

    // Every source reaching the store must be one sequence of one derived class.
    private bool Covary(
        StackProducers stack, IReadOnlyList<CilInstruction> sources, CilInstruction store, int depth, TypeSignature slot)
    {
        if (slot is not TypeDefOrRefSignature { Type: TypeDefinition contract }
            || !IsCloneOf(contract, EnumerableName)
            || _byClone[contract].Arguments.FirstOrDefault() is not { } wanted
            || _elements.KindOf(wanted) != ElementKind.Class
            || sources.Select(source => stack.TypeOf(source) is TypeDefOrRefSignature { Type: TypeDefinition one }
                    ? one
                    : null)
                .Distinct()
                .ToList() is not [{ } clone]
            || !_byClone.ContainsKey(clone))
            return false;

        var held = HeldElements(clone);
        if (held.Any(element => SignatureComparer.Default.Equals(element, wanted))
            || held.FirstOrDefault(element => _elements.KindOf(element) == ElementKind.Class
                                              && Variance.MayConvert(element, wanted)) is not { } derived
            || !_templateClones.TryGetValue(CovariantSequenceKey, out var open))
            return false;

        if (ConversionPlace(stack, sources, store, depth) is not { } place) return false;

        var rebuilt = new GenericInstanceTypeSignature(open, false, [derived, wanted]);
        if (!Wanted(rebuilt, out var instance)
            || Instance(rebuilt, instance) is not { } made
            || Declared(made.Clone, "Of") is not { } of)
            return false;

        stack.Body.Instructions.Insert(place, new CilInstruction(CilOpCodes.Call, of));

        return true;
    }

    // Converting anywhere else would also change a value that other code takes.
    private static int? ConversionPlace(
        StackProducers stack, IReadOnlyList<CilInstruction> sources, CilInstruction store, int depth)
    {
        var code = stack.Body.Instructions;
        if (depth == 0) return code.IndexOf(store);
        if (stack.SoleUpperCopy(store, depth) is { } duplicate) return code.IndexOf(duplicate) + 1;

        return sources is [var producer] && stack.Consumers(producer) is [{ Instruction: var consumer }]
                                         && consumer == store
            ? code.IndexOf(producer) + 1
            : null;
    }

    // A framework member gets a bridge for a program class comparer. A framework comparer is passed unchanged.
    private int HandComparer(StackProducers stack, int at, int depth, TypeSignature slot)
    {
        var store = stack.Body.Instructions[at];
        if (slot is not GenericInstanceTypeSignature { TypeArguments: [var element] } framework
            || _elements.KindOf(element) != ElementKind.Class
            || FrameworkName(framework.GenericType) switch
            {
                OrderInterfaceName => ForeignComparerKey,
                ComparerInterfaceName => ForeignEqualityComparerKey,
                _ => null
            } is not { } key
            || stack.Sources(store, depth) is not { Count: > 0 } sources
            || !sources.All(source => stack.TypeOf(source) is TypeDefOrRefSignature { Type: TypeDefinition })
            || ConversionPlace(stack, sources, store, depth) is not { } place
            || !_templateClones.TryGetValue(key, out var open))
            return 0;

        var rebuilt = new GenericInstanceTypeSignature(open, false, [element]);
        if (!Wanted(rebuilt, out var wanted)
            || Instance(rebuilt, wanted) is not { } made
            || Declared(made.Clone, "Of") is not { } of)
            return 0;

        stack.Body.Instructions.Insert(place, new CilInstruction(CilOpCodes.Call, of));

        return 1;
    }

    private static GenericInstanceTypeSignature? ImplementedContractOf(
        GenericInstanceTypeSignature type, string contract)
    {
        if (FrameworkName(type.GenericType) == contract) return type;
        if (type.GenericType.ResolveDefinition() is not { } definition) return null;

        var context = GenericContext.FromType(type);
        foreach (var implemented in definition.Interfaces)
            if (implemented.Interface?.ToTypeSignature(false).InstantiateGenericTypes(context) is
                    GenericInstanceTypeSignature instance
                && FrameworkName(instance.GenericType) == contract)
                return instance;

        return null;
    }

    // A framework collection with no owned template such as a sorted dictionary contains holders. An adapter over its
    // interface wraps it where an owned contract is expected.
    private bool WrapForeign(StackProducers stack, CilInstruction producer, CilInstruction store, TypeSignature slot)
    {
        if (slot is not TypeDefOrRefSignature { Type: TypeDefinition contract }
            || stack.TypeOf(producer) is not GenericInstanceTypeSignature framework
            || stack.Consumers(producer) is not [{ Instruction: var consumer }]
            || consumer != store)
            return false;

        (string Key, GenericInstanceTypeSignature Read)? adapter =
            IsCloneOf(contract, DictionaryInterfaceName) || IsCloneOf(contract, ReadOnlyDictionaryName)
                ? ImplementedContractOf(framework, DictionaryInterfaceName) is { } dictionary
                    ? (InterfaceDictionaryKey, dictionary)
                    : null
                : IsCloneOf(contract, CollectionInterfaceName) || IsCloneOf(contract, ReadOnlyCollectionName)
                    ? ImplementedContractOf(framework, CollectionInterfaceName) is { } collection
                        ? (InterfaceCollectionKey, collection)
                        : null
                    : null;
        if (adapter is not var (key, read)
            || !read.TypeArguments.Any(argument => _elements.KindOf(argument) == ElementKind.Class)
            || !_templateClones.TryGetValue(key, out var open))
            return false;

        var rebuilt = new GenericInstanceTypeSignature(open, false, [.. read.TypeArguments]);
        if (!Wanted(rebuilt, out var wanted)
            || Instance(rebuilt, wanted) is not { } made
            || Declared(made.Clone, "Of") is not { } of)
            return false;

        stack.Body.Instructions.Insert(stack.Body.Instructions.IndexOf(producer) + 1,
            new CilInstruction(CilOpCodes.Call, of));

        return true;
    }

    // Only queries that take one sequence go back to the framework's.
    private bool HandBack(CilInstruction call)
    {
        if (call.Operand is not MethodDefinition { Signature: { } signature } owned
            || !_frameworkQueries.TryGetValue(owned, out var framework)
            || signature.ParameterTypes.Count(IsSequenceInterface) != 1)
            return false;

        call.Operand = framework;

        return true;
    }

    // Finds the place after the last element store and before the next argument starts. Branches are allowed if every
    // path through the filling reaches its end.
    private int? FilledPlace(StackProducers stack, CilInstruction producer, int start, int at)
    {
        var body = stack.Body;
        var place = start + 1;
        for (var next = start + 1; next < at; next++)
            if (IsElementStore(body.Instructions[next]) && stack.Find(body.Instructions[next], 2) == producer)
                place = next + 1;

        return IsClosed(body, start + 1, place - 1) ? place : null;
    }

    // Nothing outside a run of instructions branches into it and nothing inside it branches out of it.
    private static bool IsClosed(CilMethodBody body, int first, int last)
    {
        var code = body.Instructions;
        for (var at = 0; at < code.Count; at++)
        {
            var inside = at >= first && at <= last;
            foreach (var target in TargetsOf(code[at]))
            {
                var landing = code.IndexOf(target);
                if (inside != (landing >= first && landing <= last)) return false;
            }
        }

        return true;
    }

    private static IEnumerable<CilInstruction> TargetsOf(CilInstruction instruction)
    {
        return instruction.Labels().OfType<CilInstructionLabel>().Select(label => label.Instruction)
            .OfType<CilInstruction>();
    }

    private static bool IsElementStore(CilInstruction instruction)
    {
        return instruction.OpCode.Code is CilCode.Stelem or CilCode.Stelem_Ref or CilCode.Stelem_I or CilCode.Stelem_I1
            or CilCode.Stelem_I2 or CilCode.Stelem_I4 or CilCode.Stelem_I8 or CilCode.Stelem_R4 or CilCode.Stelem_R8;
    }

    private static bool IsRead(CilInstruction producer)
    {
        return producer.IsLdloc() || producer.IsLdarg()
                                  || producer.OpCode.Code is CilCode.Ldfld or CilCode.Ldsfld or CilCode.Ldelem
                                      or CilCode.Ldelem_Ref;
    }

    private void Note(StackProducers stack, IEnumerable<CilInstruction> sources)
    {
        foreach (var source in sources)
            if (stack.TypeOf(source) is TypeDefOrRefSignature { Type: TypeDefinition clone }
                && IsSequenceClass(clone))
                _sequenced.Add(clone);
    }

    private bool IsSequenceClass(TypeDefinition clone)
    {
        return _byClone.ContainsKey(clone)
               && !clone.IsInterface
               && !clone.IsValueType
               && clone.Interfaces.Any(one => one.Interface is TypeDefinition contract && IsSequenceInterface(contract));
    }

    private void DropSequences(TypeDefinition clone)
    {
        foreach (var one in clone.Interfaces.ToList())
            if (one.Interface is TypeDefinition contract && IsSequenceInterface(contract))
                clone.Interfaces.Remove(one);

        foreach (var implementation in clone.MethodImplementations.ToList())
            if (implementation.Body is MethodDefinition body && !clone.Methods.Contains(body))
                clone.MethodImplementations.Remove(implementation);
    }

    private bool IsShownOwned(StackProducers stack, CilInstruction source)
    {
        return source.OpCode.Code == CilCode.Ldnull
               || (stack.TypeOf(source) is { } type && IsProgramClass(type));
    }

    private bool IsProgramClass(TypeSignature type)
    {
        return IsSequenceInterface(type)
               || (type is TypeDefOrRefSignature { Type: TypeDefinition owned } && IsSequenceClass(owned))
               || (type is TypeDefOrRefSignature { Type: TypeDefinition definition }
                   && ReferenceEquals(definition.DeclaringModule, _module)
                   && !definition.IsValueType
                   && !_byClone.ContainsKey(definition)
                   && !_templates.Contains(definition));
    }
}
