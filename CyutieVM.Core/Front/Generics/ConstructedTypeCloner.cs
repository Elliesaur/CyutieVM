using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Front.Arrays;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Collections;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Front.Generics;

/// <summary>
///     Replaces each constructed instantiation of a generic type the module declares with a type of its own.
/// </summary>
internal sealed partial class ConstructedTypeCloner
{
    private const string ListName = "System.Collections.Generic.List`1";
    private const string HashSetName = "System.Collections.Generic.HashSet`1";
    private const string QueueName = "System.Collections.Generic.Queue`1";
    private const string StackName = "System.Collections.Generic.Stack`1";
    private const string DictionaryName = "System.Collections.Generic.Dictionary`2";
    private const string KeysName = DictionaryName + "/KeyCollection";
    private const string ValuesName = DictionaryName + "/ValueCollection";
    private const string ComparerName = "System.Collections.Generic.Comparer`1";
    private const string EqualityComparerName = "System.Collections.Generic.EqualityComparer`1";
    private const string ComparerInterfaceName = "System.Collections.Generic.IEqualityComparer`1";
    private const string OrderInterfaceName = "System.Collections.Generic.IComparer`1";
    private const string EnumerableName = "System.Collections.Generic.IEnumerable`1";
    private const string EnumeratorName = "System.Collections.Generic.IEnumerator`1";
    private const string ReferenceTuple2Name = "System.Tuple`2";
    private const string ReferenceTuple3Name = "System.Tuple`3";
    private const string ReadOnlyCollectionName = "System.Collections.Generic.IReadOnlyCollection`1";
    private const string ReadOnlyListName = "System.Collections.Generic.IReadOnlyList`1";
    private const string ReadOnlySetName = "System.Collections.Generic.IReadOnlySet`1";
    private const string ReadOnlyViewName = "System.Collections.ObjectModel.ReadOnlyCollection`1";
    private const string ReadOnlyDictionaryName = "System.Collections.Generic.IReadOnlyDictionary`2";
    private const string DictionaryInterfaceName = "System.Collections.Generic.IDictionary`2";
    private const string CollectionInterfaceName = "System.Collections.Generic.ICollection`1";
    private const string ListInterfaceName = "System.Collections.Generic.IList`1";
    private const string OrderedName = "System.Linq.IOrderedEnumerable`1";
    private const string GroupingName = "System.Linq.IGrouping`2";
    private const string LookupName = "System.Linq.ILookup`2";
    private const string GridKey = "System.Array[,]";
    private const string ConverterKey = "CyutieVM.OwnedConverter";
    private const string FrameworkConverterKey = "CyutieVM.FrameworkConverter";
    private const string PrimesKey = "CyutieVM.OwnedPrimes";
    private const string DelegateComparerKey = "CyutieVM.OwnedDelegateComparer";
    private const string ClassComparerKey = "CyutieVM.OwnedClassComparer";
    private const string ClassEqualityComparerKey = "CyutieVM.OwnedClassEqualityComparer";
    private const string SequenceKey = "CyutieVM.OwnedSequence";
    private const string OrderAdapterKey = "CyutieVM.OwnedComparerAdapter";
    private const string ListWalkerKey = "CyutieVM.OwnedListWalker";
    private const string SetWalkerKey = "CyutieVM.OwnedHashSetWalker";
    private const string QueueWalkerKey = "CyutieVM.OwnedQueueWalker";
    private const string StackWalkerKey = "CyutieVM.OwnedStackWalker";
    private const string DictionaryWalkerKey = "CyutieVM.OwnedDictionaryWalker";
    private const string KeysWalkerKey = "CyutieVM.OwnedKeysWalker";
    private const string ValuesWalkerKey = "CyutieVM.OwnedValuesWalker";
    private const string ArraySequenceKey = "CyutieVM.OwnedArraySequence";
    private const string QueryKey = "CyutieVM.OwnedQuery";
    private const string FilterKey = "CyutieVM.OwnedFilter";
    private const string FilterWalkerKey = "CyutieVM.OwnedFilterWalker";
    private const string WhileKey = "CyutieVM.OwnedWhile";
    private const string WhileWalkerKey = "CyutieVM.OwnedWhileWalker";
    private const string PartitionKey = "CyutieVM.OwnedPartition";
    private const string PartitionWalkerKey = "CyutieVM.OwnedPartitionWalker";
    private const string DistinctKey = "CyutieVM.OwnedDistinct";
    private const string DistinctWalkerKey = "CyutieVM.OwnedDistinctWalker";
    private const string DistinctByKey = "CyutieVM.OwnedDistinctBy";
    private const string DistinctByWalkerKey = "CyutieVM.OwnedDistinctByWalker";
    private const string ReverseKey = "CyutieVM.OwnedReverse";
    private const string ReverseWalkerKey = "CyutieVM.OwnedReverseWalker";
    private const string RepeatKey = "CyutieVM.OwnedRepeat";
    private const string ConcatKey = "CyutieVM.OwnedConcat";
    private const string ConcatWalkerKey = "CyutieVM.OwnedConcatWalker";
    private const string SetFilterKey = "CyutieVM.OwnedSetFilter";
    private const string SetFilterWalkerKey = "CyutieVM.OwnedSetFilterWalker";
    private const string CastsKey = "CyutieVM.OwnedCasts";
    private const string CastKey = "CyutieVM.OwnedCast";
    private const string CastWalkerKey = "CyutieVM.OwnedCastWalker";
    private const string InterfaceCollectionKey = "CyutieVM.InterfaceCollection";
    private const string InterfaceReadOnlyListKey = "CyutieVM.InterfaceReadOnlyList";
    private const string InterfaceDictionaryKey = "CyutieVM.InterfaceDictionary";
    private const string InterfacePairWalkerKey = "CyutieVM.InterfacePairWalker";
    private const string CovariantSequenceKey = "CyutieVM.CovariantSequence";
    private const string CovariantWalkerKey = "CyutieVM.CovariantWalker";
    private const string ForeignComparerKey = "CyutieVM.ForeignComparer";
    private const string ForeignEqualityComparerKey = "CyutieVM.ForeignEqualityComparer";
    private const string CollectionExtensionsKey = "CyutieVM.OwnedCollectionExtensions";
    private const string RepeatWalkerKey = "CyutieVM.OwnedRepeatWalker";
    private const string LiveArrayKey = "CyutieVM.LiveArray";
    private const string GroupKey = "CyutieVM.OwnedGroup";
    private const string GroupByKey = "CyutieVM.OwnedGroupBy";
    private const string GroupsKey = "CyutieVM.OwnedGroups";
    private const string LookupKey = "CyutieVM.OwnedLookup";
    private const string ProjectionKey = "CyutieVM.OwnedProjection";
    private const string SelectKey = "CyutieVM.OwnedSelect";
    private const string SelectWalkerKey = "CyutieVM.OwnedSelectWalker";
    private const string SelectManyKey = "CyutieVM.OwnedSelectMany";
    private const string SelectManyWalkerKey = "CyutieVM.OwnedSelectManyWalker";
    private const string IndexedSelectKey = "CyutieVM.OwnedIndexedSelect";
    private const string IndexedSelectWalkerKey = "CyutieVM.OwnedIndexedSelectWalker";
    private const string IndexedSelectManyKey = "CyutieVM.OwnedIndexedSelectMany";
    private const string IndexedSelectManyWalkerKey = "CyutieVM.OwnedIndexedSelectManyWalker";
    private const string ForeignProjectionKey = "CyutieVM.ForeignProjection";
    private const string KeyedProjectionKey = "CyutieVM.KeyedProjection";
    private const string InwardProjectionKey = "CyutieVM.InwardProjection";
    private const string ForeignSelectKey = "CyutieVM.ForeignSelect";
    private const string ForeignSelectManyKey = "CyutieVM.ForeignSelectMany";
    private const string ForeignZipKey = "CyutieVM.ForeignZip";
    private const string ForeignSequenceKey = "CyutieVM.ForeignSequence";
    private const string ForeignCollectionKey = "CyutieVM.ForeignCollection";
    private const string ForeignEnumeratorKey = "CyutieVM.ForeignEnumerator";
    private const string ForeignWalkerKey = "CyutieVM.ForeignWalker";
    private const string ListViewKey = "CyutieVM.ListView";
    private const string ListViewWalkerKey = "CyutieVM.ListViewWalker";
    private const string ArrayRoutinesKey = "CyutieVM.OwnedArrayRoutines";
    private const string OrderingKey = "CyutieVM.OwnedOrdering";
    private const string OrderedKey = "CyutieVM.OwnedOrdered";
    private const string OrderLevelKey = "CyutieVM.OwnedOrderLevel";
    private const string OrderLevelContractKey = "CyutieVM.OwnedOrderLevelContract";
    private const string ArrayWalkerKey = "CyutieVM.OwnedArrayWalker";
    private const string InterfaceSequenceKey = "CyutieVM.InterfaceSequence";
    private const string InterfaceWalkerKey = "CyutieVM.InterfaceWalker";

    private static readonly (string Framework, Type Template)[] Frameworks =
    [
        (ListName, typeof(CustomList<>)),
        (ListName + "/Enumerator", typeof(CustomListEnumerator<>)),
        ("System.Collections.Generic.Dictionary`2", typeof(CustomDictionary<,>)),
        ("System.Collections.Generic.Dictionary`2/Enumerator", typeof(CustomDictionaryEnumerator<,>)),
        (KeysName, typeof(CustomKeys<,>)),
        (KeysName + "/Enumerator", typeof(CustomKeysEnumerator<,>)),
        (ValuesName, typeof(CustomValues<,>)),
        (ValuesName + "/Enumerator", typeof(CustomValuesEnumerator<,>)),
        ("System.Collections.Generic.KeyValuePair`2", typeof(CustomKeyValuePair<,>)),
        ("System.Collections.Generic.HashSet`1", typeof(CustomHashSet<>)),
        ("System.Collections.Generic.HashSet`1/Enumerator", typeof(CustomHashSetEnumerator<>)),
        ("System.Collections.Generic.Queue`1", typeof(CustomQueue<>)),
        ("System.Collections.Generic.Queue`1/Enumerator", typeof(CustomQueueEnumerator<>)),
        ("System.Collections.Generic.Stack`1", typeof(CustomStack<>)),
        ("System.Collections.Generic.Stack`1/Enumerator", typeof(CustomStackEnumerator<>)),
        ("System.Collections.Generic.EqualityComparer`1", typeof(CustomEqualityComparer<>)),
        ("System.Collections.Generic.IEqualityComparer`1", typeof(ICustomEqualityComparer<>)),
        ("System.Collections.Generic.Comparer`1", typeof(CustomComparer<>)),
        (OrderInterfaceName, typeof(ICustomComparer<>)),
        (EnumerableName, typeof(ICustomEnumerable<>)),
        (EnumeratorName, typeof(ICustomEnumerator<>)),
        (ReadOnlyCollectionName, typeof(ICustomReadOnlyCollection<>)),
        (ReadOnlyListName, typeof(ICustomReadOnlyList<>)),
        (ReadOnlySetName, typeof(ICustomReadOnlySet<>)),
        (ReadOnlyDictionaryName, typeof(ICustomReadOnlyDictionary<,>)),
        (DictionaryInterfaceName, typeof(ICustomDictionary<,>)),
        (CollectionInterfaceName, typeof(ICustomCollection<>)),
        (ListInterfaceName, typeof(ICustomList<>)),
        (OrderedName, typeof(ICustomOrderedEnumerable<>)),
        (GroupingName, typeof(ICustomGrouping<,>)),
        (LookupName, typeof(ICustomLookup<,>)),
        (ReferenceTuple2Name, typeof(CustomReferenceTuple2<,>)),
        (ReferenceTuple3Name, typeof(CustomReferenceTuple3<,,>))
    ];

    private static readonly (string Framework, Type Template)[] Tuples =
    [
        ("System.ValueTuple`2", typeof(CustomTuple2<,>)),
        ("System.ValueTuple`3", typeof(CustomTuple3<,,>)),
        ("System.ValueTuple`4", typeof(CustomTuple4<,,,>)),
        ("System.ValueTuple`5", typeof(CustomTuple5<,,,,>)),
        ("System.ValueTuple`6", typeof(CustomTuple6<,,,,,>)),
        ("System.ValueTuple`7", typeof(CustomTuple7<,,,,,,>))
    ];

    // Spans are replaced for every element type because the engine holds no reference into memory it does not own.
    private static readonly (string Framework, Type Template)[] Spans =
    [
        ("System.Span`1", typeof(CustomSpan<>)),
        ("System.ReadOnlySpan`1", typeof(CustomReadOnlySpan<>))
    ];

    private static readonly string[] HostFacingKeys =
    [
        ForeignSequenceKey, ForeignCollectionKey, ForeignEnumeratorKey, ForeignWalkerKey, ForeignComparerKey,
        ForeignEqualityComparerKey, InterfaceSequenceKey, InterfaceWalkerKey, InterfaceCollectionKey,
        InterfaceReadOnlyListKey,
        InterfaceDictionaryKey, InterfacePairWalkerKey
    ];

    private static readonly (string Framework, Type Template)[] Templates =
    [
        .. Frameworks,
        .. Tuples,
        .. Spans,
        (ReadOnlyViewName, typeof(CustomArrayListing<>)),
        (FrameworkNullables.FullName, typeof(CustomNullable<>)),
        (GridKey, typeof(CustomGrid<>)),
        (ConverterKey, typeof(CustomConverter<,>)),
        (FrameworkConverterKey, typeof(FrameworkConverter<,>)),
        (PrimesKey, typeof(CustomPrimes)),
        (DelegateComparerKey, typeof(CustomDelegateComparer<>)),
        (ClassComparerKey, typeof(CustomClassComparer<>)),
        (ClassEqualityComparerKey, typeof(CustomClassEqualityComparer<>)),
        (SequenceKey, typeof(CustomSequence<>)),
        (OrderAdapterKey, typeof(CustomComparerAdapter<>)),
        (ListWalkerKey, typeof(CustomListWalker<>)),
        (SetWalkerKey, typeof(CustomHashSetWalker<>)),
        (QueueWalkerKey, typeof(CustomQueueWalker<>)),
        (StackWalkerKey, typeof(CustomStackWalker<>)),
        (DictionaryWalkerKey, typeof(CustomDictionaryWalker<,>)),
        (KeysWalkerKey, typeof(CustomKeysWalker<,>)),
        (ValuesWalkerKey, typeof(CustomValuesWalker<,>)),
        (ArraySequenceKey, typeof(CustomArraySequence<>)),
        (QueryKey, typeof(CustomLinq<>)),
        (FilterKey, typeof(CustomWhere<>)),
        (FilterWalkerKey, typeof(CustomWhereWalker<>)),
        (WhileKey, typeof(CustomWhile<>)),
        (WhileWalkerKey, typeof(CustomWhileWalker<>)),
        (PartitionKey, typeof(CustomPartition<>)),
        (PartitionWalkerKey, typeof(CustomPartitionWalker<>)),
        (DistinctKey, typeof(CustomDistinct<>)),
        (DistinctWalkerKey, typeof(CustomDistinctWalker<>)),
        (DistinctByKey, typeof(CustomDistinctBy<,>)),
        (DistinctByWalkerKey, typeof(CustomDistinctByWalker<,>)),
        (ReverseKey, typeof(CustomReverse<>)),
        (ReverseWalkerKey, typeof(CustomReverseWalker<>)),
        (RepeatKey, typeof(CustomRepeat<>)),
        (ConcatKey, typeof(CustomConcat<>)),
        (ConcatWalkerKey, typeof(CustomConcatWalker<>)),
        (SetFilterKey, typeof(CustomSetFilter<>)),
        (SetFilterWalkerKey, typeof(CustomSetFilterWalker<>)),
        (CastsKey, typeof(CustomCasts<,>)),
        (CastKey, typeof(CustomCast<,>)),
        (CastWalkerKey, typeof(CustomCastWalker<,>)),
        (InterfaceCollectionKey, typeof(CustomInterfaceCollection<>)),
        (InterfaceReadOnlyListKey, typeof(CustomInterfaceReadOnlyList<>)),
        (InterfaceDictionaryKey, typeof(CustomInterfaceDictionary<,>)),
        (InterfacePairWalkerKey, typeof(CustomInterfacePairWalker<,>)),
        (CovariantSequenceKey, typeof(CustomCovariantSequence<,>)),
        (CovariantWalkerKey, typeof(CustomCovariantWalker<,>)),
        (ForeignComparerKey, typeof(CustomForeignComparer<>)),
        (ForeignEqualityComparerKey, typeof(CustomForeignEqualityComparer<>)),
        (CollectionExtensionsKey, typeof(CustomCollectionExtensions<,>)),
        (RepeatWalkerKey, typeof(CustomRepeatWalker<>)),
        (LiveArrayKey, typeof(CustomLiveArray<>)),
        (GroupKey, typeof(CustomGrouping<,>)),
        (GroupByKey, typeof(CustomGroupBy<,>)),
        (GroupsKey, typeof(CustomGroups<,>)),
        (LookupKey, typeof(CustomLookup<,>)),
        (ProjectionKey, typeof(CustomProjection<,>)),
        (SelectKey, typeof(CustomSelect<,>)),
        (SelectWalkerKey, typeof(CustomSelectWalker<,>)),
        (SelectManyKey, typeof(CustomSelectMany<,>)),
        (SelectManyWalkerKey, typeof(CustomSelectManyWalker<,>)),
        (IndexedSelectKey, typeof(CustomIndexedSelect<,>)),
        (IndexedSelectWalkerKey, typeof(CustomIndexedSelectWalker<,>)),
        (IndexedSelectManyKey, typeof(CustomIndexedSelectMany<,>)),
        (IndexedSelectManyWalkerKey, typeof(CustomIndexedSelectManyWalker<,>)),
        (ForeignProjectionKey, typeof(CustomForeignProjection<,>)),
        (KeyedProjectionKey, typeof(CustomKeyedProjection<,,>)),
        (InwardProjectionKey, typeof(CustomInwardProjection<,>)),
        (ForeignSelectKey, typeof(CustomForeignSelect<,>)),
        (ForeignSelectManyKey, typeof(CustomForeignSelectMany<,>)),
        (ForeignZipKey, typeof(CustomForeignZip<,,>)),
        (ForeignSequenceKey, typeof(CustomForeignSequence<>)),
        (ForeignCollectionKey, typeof(CustomForeignCollection<>)),
        (ForeignEnumeratorKey, typeof(CustomForeignEnumerator<>)),
        (ForeignWalkerKey, typeof(CustomForeignWalker<>)),
        (ListViewKey, typeof(CustomListView<>)),
        (ListViewWalkerKey, typeof(CustomListViewWalker<>)),
        (ArrayRoutinesKey, typeof(CustomArrayRoutines<>)),
        (OrderingKey, typeof(CustomOrdering<,>)),
        (OrderedKey, typeof(CustomOrdered<>)),
        (OrderLevelKey, typeof(CustomOrderLevel<,>)),
        (OrderLevelContractKey, typeof(ICustomOrderLevel<>)),
        (ArrayWalkerKey, typeof(CustomArrayWalker<>)),
        (InterfaceSequenceKey, typeof(CustomInterfaceSequence<>)),
        (InterfaceWalkerKey, typeof(CustomInterfaceWalker<>)),
        (TaskResultKey, typeof(CustomTaskResult<>)),
        (TaskResultsKey, typeof(CustomTaskResults<>))
    ];

    private readonly ModuleDefinition _module;
    private readonly HashSet<TypeDefinition> _bases = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<TypeDefinition> _implementors = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<TypeDefinition> _opens = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> _taken = [];
    private readonly Dictionary<string, ClonedType?> _made = [];
    private readonly Dictionary<TypeDefinition, ClonedType> _byClone = new(ReferenceEqualityComparer.Instance);
    private readonly Queue<TypeDefinition> _pending = new();
    private readonly OwnedElements _elements;
    private readonly bool _exported;
    private readonly HashSet<string> _crossingTuples;
    private readonly bool _nullables;

    // Delegate types with a nullable that are passed to the framework keep the framework's nullable along with their
    // target methods.
    private readonly HashSet<string> _crossingDelegates;
    private readonly HashSet<MethodDefinition> _bound;

    // The instructions of each conversion that keep the framework's nullable.
    private readonly HashSet<CilInstruction> _frameworkHalves = new(ReferenceEqualityComparer.Instance);
    private readonly bool _grids;
    private readonly HashSet<TypeDefinition> _holders = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<TypeDefinition> _templates = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, TypeDefinition> _templateClones = [];
    private readonly Dictionary<MethodDefinition, MethodDefinition> _adapters = new(ReferenceEqualityComparer.Instance);
    private readonly IReadOnlySet<MethodDefinition> _kept;

    private MethodDefinition? _rewritten;

    // Template members that need a member the rebuilt type lacks with the reason. They are refused only if pruning
    // keeps them.
    private readonly Dictionary<MethodDefinition, string> _unrebuilt = new(ReferenceEqualityComparer.Instance);

    private bool _frameworkSpans;

    // Set for clones of host facing templates. Their framework collection types stay as they are.
    private bool _hostFacing;

    // The framework query behind each owned query over arrays for calls in code run by the CLR.
    private readonly Dictionary<MethodDefinition, MethodSpecification> _frameworkQueries =
        new(ReferenceEqualityComparer.Instance);
    private int _serial;

    private ConstructedTypeCloner(
        ModuleDefinition module, bool exported, IReadOnlySet<MethodDefinition> kept)
    {
        _module = module;
        _crossingTuples = FrameworkTuples.Crossing(module, exported);
        _elements = new OwnedElements(module, _crossingTuples);
        _exported = exported;
        _kept = kept;
        _crossingDelegates = exported
            ? new HashSet<string>(StringComparer.Ordinal)
            : FrameworkNullables.CrossingDelegates(module, _crossingTuples);
        var bound = FrameworkNullables.BoundTargets(module, _crossingDelegates);
        _bound = bound ?? new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
        _nullables = !exported && bound is not null
                               && !FrameworkNullables.MustKeepFramework(module, _crossingTuples, _crossingDelegates);
        if (_nullables) FrameworkNullables.Own(module);
        _grids = !exported && RectangularArrays.Replaceable(module);
        if (_grids) RectangularArrays.ExpandLiterals(module);
    }

    /// <summary>Clones each instantiation of the module's generic types that can be cloned.</summary>
    public static void Run(
        ModuleDefinition module, bool exported, IReadOnlySet<MethodDefinition> kept)
    {
        new ConstructedTypeCloner(module, exported, kept).Run();
    }

    private void Run()
    {
        var lengths = Lengths();

        foreach (var type in _module.GetAllTypes())
            _taken.Add($"{type.Namespace}.{type.Name}");

        ReadComparers();
        FindBases();
        FindImplementors();

        foreach (var holder in StructHolders.Find(_module, type => IsModuleType(type) && !type.IsValueType
                                                                    && type.GenericParameters.Count > 0
                                                                    && !(_exported && type.IsPublic)))
            _holders.Add(holder);

        List<TypeDefinition> declared = [.. _module.GetAllTypes()];
        foreach (var type in declared)
            Rewrite(type, null);

        DrainPending();
        ReadCurrentThroughPointer();
        ShapeSequenceClasses();
        CheckSequences();
        DrainPending();
        NameComparers();
        PruneUnused();
        RefuseUnrebuilt();
        PruneUnnamed();
        RemoveUnreached();
        StripHostInterfaces();
        SizeLengthened(lengths);
    }

    private Dictionary<CilMethodBody, int> Lengths()
    {
        Dictionary<CilMethodBody, int> lengths = [];
        foreach (var type in _module.GetAllTypes())
        foreach (var method in type.Methods)
            if (method.CilMethodBody is { } body)
                lengths[body] = body.Instructions.Count;

        return lengths;
    }

    private void SizeLengthened(Dictionary<CilMethodBody, int> lengths)
    {
        foreach (var type in _module.GetAllTypes())
        foreach (var method in type.Methods)
            if (method.CilMethodBody is { } body
                && (!lengths.TryGetValue(body, out var was) || was != body.Instructions.Count))
                body.SizeBranches();
    }

    private void DrainPending()
    {
        while (_pending.Count > 0 || _pendingMethods.Count > 0)
        {
            if (_pending.TryDequeue(out var clone))
            {
                Rewrite(clone, _byClone[clone]);
                continue;
            }

            var (owner, method) = _pendingMethods.Dequeue();
            owner.Methods.Add(method);
            RewriteMethod(method, null);
        }
    }

    private void FindBases()
    {
        foreach (var type in _module.GetAllTypes())
            if (BaseOf(type) is { } open)
                _bases.Add(open);

        bool grew;
        do
        {
            grew = false;
            foreach (var open in _bases.ToList())
                if (BaseOf(open) is { } above && _bases.Add(above))
                    grew = true;
        } while (grew);
    }

    // A library's public class is cloned only when a program class derives from it or it implements a cloned contract.
    private bool IsClonedClass(TypeDefinition definition)
    {
        return !definition.IsInterface && !(_exported && definition.IsPublic);
    }

    private TypeDefinition? BaseOf(TypeDefinition type)
    {
        return type.BaseType is TypeSpecification { Signature: GenericInstanceTypeSignature { GenericType: TypeDefinition open } }
               && !open.IsValueType
               && IsModuleType(open)
            ? open
            : null;
    }

    // A class nested in a class that is not generic is cloned beside it to keep its access to private members. One
    // nested in a generic class is cloned with that class.
    private bool IsModuleType(TypeDefinition open)
    {
        if (!ReferenceEquals(open.DeclaringModule, _module) || !GenericTypeSpecializer.SpecializesNested(open))
            return false;

        for (var outer = open.DeclaringType; outer is not null; outer = outer.DeclaringType)
            if (outer.GenericParameters.Count > 0)
                return false;

        return true;
    }

    private bool Wanted(GenericInstanceTypeSignature generic, out TypeDefinition open)
    {
        open = (generic.GenericType as TypeDefinition)!;

        if (CollectionTemplateFor(generic) is { } template)
        {
            open = template;

            return generic.TypeArguments.All(Concrete);
        }

        if (generic.GenericType is not TypeDefinition definition
            || definition.GenericParameters.Count != generic.TypeArguments.Count
            || !generic.TypeArguments.All(Concrete))
            return false;

        if (IsWrittenOver(definition, generic)) return true;

        return IsModuleType(definition)
               && (definition.IsValueType || _bases.Contains(definition) || _templates.Contains(definition)
                   || _holders.Contains(definition) || _implementors.Contains(definition) || IsClonedClass(definition)
                   || (definition.IsInterface && IsClonedContract(definition)));
    }

    // Lambdas, closures and iterators of a generic method in a non-generic class are cloned when instantiated over a
    // program struct or a replaced type.
    private bool IsWrittenOver(TypeDefinition definition, GenericInstanceTypeSignature generic)
    {
        return ReferenceEquals(definition.DeclaringModule, _module)
               && definition.DeclaringType is { GenericParameters.Count: 0 }
               && definition.Name?.ToString() is ['<', ..]
               && GenericTypeSpecializer.SpecializesNested(definition)
               && generic.TypeArguments.Any(argument => _elements.IsStruct(argument) || Changed(argument, MapType(argument)));
    }

    private TypeDefinition? CollectionTemplateFor(GenericInstanceTypeSignature generic)
    {
        if (generic.GenericType is not TypeReference reference) return null;

        var name = FrameworkName(reference);
        var anyElement = Tuples.Any(entry => entry.Framework == name)
                         || (!_exported && !_frameworkSpans && Spans.Any(entry => entry.Framework == name))
                         || (_nullables && name == FrameworkNullables.FullName);

        // The framework's read only view of an array of arrays would read an array the host does not have. It is
        // rebuilt as the listing of the array.
        var view = name == ReadOnlyViewName && generic.TypeArguments is [SzArrayTypeSignature];
        var comparer = name is EqualityComparerName or ComparerName or ComparerInterfaceName or OrderInterfaceName;
        if (_hostFacing) return null;

        var sequence = name is EnumerableName or EnumeratorName or ReadOnlyCollectionName or ReadOnlyListName
            or ReadOnlySetName or OrderedName or GroupingName or LookupName;
        var delegates = name == EqualityComparerName && generic.TypeArguments.Any(_elements.IsDelegate);
        // A tuple class is rebuilt when one of its items is. A rebuilt sequence counts as an item.
        var tupleOfOwned = name is ReferenceTuple2Name or ReferenceTuple3Name
                           && generic.TypeArguments.Any(argument => Changed(argument, MapType(argument)));
        // The collection and list contracts are rebuilt over a struct of the program. Over arrays the framework's stay.
        var role = sequence ? ElementRole.Sequence
            : comparer ? ElementRole.Comparer
            : name is CollectionInterfaceName or ListInterfaceName ? ElementRole.Contract
            : ElementRole.Collection;
        if (!anyElement && !view && !delegates && !tupleOfOwned && (!Frameworks.Any(entry => entry.Framework == name)
                                                   || !generic.TypeArguments.Any(
                                                       argument => _elements.Places(argument, role))))
            return null;

        if (_templateClones.Count == 0) CloneTemplates();

        return _templateClones[delegates ? DelegateComparerKey : ClassComparerKeyOf(name, generic) ?? name];
    }

    // The default comparers over a program class are separate from the struct ones because a class may be neither
    // comparable nor equatable.
    private string? ClassComparerKeyOf(string name, GenericInstanceTypeSignature generic)
    {
        if (generic.TypeArguments is not [var element] || _elements.KindOf(element) != ElementKind.Class) return null;

        return name switch
        {
            ComparerName => ClassComparerKey,
            EqualityComparerName => ClassEqualityComparerKey,
            _ => null
        };
    }

    /// <summary>Determines whether a member of a cloned framework collection takes one of its type arguments.</summary>
    internal static bool TakesCloneElement(IMethodDescriptor member, TypeSignature parameter)
    {
        if (member.DeclaringType is not TypeSpecification { Signature: GenericInstanceTypeSignature owner }) return false;

        var name = FrameworkName(owner.GenericType);

        return Frameworks.Any(entry => entry.Framework == name)
               && owner.TypeArguments.Any(argument => SignatureComparer.Default.Equals(argument, parameter));
    }

    /// <summary>Determines whether a framework collection is rebuilt over a program struct.</summary>
    internal static bool IsRebuiltCollection(GenericInstanceTypeSignature collection)
    {
        var name = FrameworkName(collection.GenericType);

        return Frameworks.Any(entry => entry.Framework == name);
    }

    internal static string FrameworkNameOf(Type type)
    {
        return Frameworks.FirstOrDefault(entry => entry.Template == type).Framework ?? type.FullName ?? type.Name;
    }

    /// <summary>Returns null or the template that replaces a framework collection or interface.</summary>
    internal static Type? TemplateOf(ITypeDescriptor framework)
    {
        var name = FrameworkName(framework);

        return Frameworks.FirstOrDefault(entry => entry.Framework == name).Template;
    }

    private static string FrameworkName(ITypeDescriptor type)
    {
        return type.DeclaringType is { } declaring ? $"{FrameworkName(declaring)}/{type.Name}" : type.FullName;
    }

    // A sequence over arrays is the owned one only where an owned query takes it. Program members that take one keep
    // their signatures.
    private TypeSignature QueriedSequence(TypeSignature parameter)
    {
        if (parameter is not GenericInstanceTypeSignature
            {
                GenericType: TypeReference sequence, TypeArguments: [SzArrayTypeSignature]
            } generic
            || FrameworkName(sequence) != EnumerableName)
            return parameter;

        var open = _templateClones[EnumerableName];
        var owned = new GenericInstanceTypeSignature(open, false, [.. generic.TypeArguments]);

        return Wanted(owned, out var wanted) && Instance(owned, wanted) is { } made
            ? made.Clone.ToTypeSignature(false)
            : parameter;
    }

    private void CloneTemplates()
    {
        var clones = TemplateCloner.Clone(_module, [.. Templates.Select(entry => entry.Template)]);
        for (var at = 0; at < clones.Count; at++)
        {
            _templateClones[Templates[at].Framework] = clones[at];
            _templates.Add(clones[at]);
            _opens.Add(clones[at]);
            _taken.Add($"{clones[at].Namespace}.{clones[at].Name}");
        }

        ShapeDelegateComparer(_templateClones[DelegateComparerKey]);
    }

    private static bool Concrete(TypeSignature signature)
    {
        return signature switch
        {
            GenericParameterSignature => false,
            FunctionPointerTypeSignature => false,
            GenericInstanceTypeSignature generic => generic.TypeArguments.All(Concrete),
            TypeSpecificationSignature wrapper => Concrete(wrapper.BaseType),
            _ => true
        };
    }

    private void Rewrite(TypeDefinition type, ClonedType? made)
    {
        if (made is null && type.GenericParameters.Count > 0) return;

        var outer = _hostFacing;
        _hostFacing = IsHostFacing(type);
        try
        {
            RewriteMembers(type, made);
        }
        finally
        {
            _hostFacing = outer;
        }
    }

    private void RewriteMembers(TypeDefinition type, ClonedType? made)
    {
        if (type.BaseType is TypeSpecification { Signature: { } baseSignature }
            && Mapped(baseSignature, made) is var baseMapped
            && Changed(baseSignature, baseMapped))
            type.BaseType = Define(baseMapped);

        foreach (var implementation in type.Interfaces)
            if (implementation.Interface is TypeSpecification { Signature: { } interfaceSignature }
                && Mapped(interfaceSignature, made) is var interfaceMapped
                && Changed(interfaceSignature, interfaceMapped))
                implementation.Interface = Define(interfaceMapped);

        for (var at = 0; at < type.MethodImplementations.Count; at++)
        {
            var implementation = type.MethodImplementations[at];
            if (implementation.Declaration is MemberReference { Parent: TypeSpecification } declaration
                && Member(declaration, made) is IMethodDefOrRef rebound)
                type.MethodImplementations[at] = new MethodImplementation(rebound, implementation.Body);
        }

        foreach (var field in type.Fields)
            if (field.Signature is { } fieldSignature
                && MapType(fieldSignature.FieldType) is var fieldMapped
                && !ReferenceEquals(fieldMapped, fieldSignature.FieldType))
                field.Signature = new FieldSignature(fieldSignature.Attributes, fieldMapped);

        foreach (var method in type.Methods)
            RewriteMethod(method, made);
    }

    private void RewriteMethod(MethodDefinition method, ClonedType? made)
    {
        RewriteSignature(method);

        if (method.CilMethodBody is not { } body) return;

        _rewritten = method;
        if (_nullables && made is null) FrameNullables(method, body);

        // A body the CLR runs keeps the framework's spans when none of them reaches engine code.
        _frameworkSpans = _kept.Contains(method) && !ExchangesSpans(method, body);
        foreach (var local in body.LocalVariables)
            if (MapType(local.VariableType) is var localMapped
                && !ReferenceEquals(localMapped, local.VariableType))
                local.VariableType = localMapped;

        var stack = LiftedBody.Of(body).Stack;
        for (var at = 0; at < body.Instructions.Count; at++)
        {
            var instruction = body.Instructions[at];
            if (_frameworkHalves.Contains(instruction)) continue;

            var previous = at > 0 ? body.Instructions[at - 1] : null;
            if (HoldResult(body, ref at, made) || RetargetArguments(stack, ref at, made) || ConvertAll(body, at, made)
                || ReadItem(body, ref at, made))
                continue;

            var replacement = previous is null
                ? null
                : StructCall(previous, instruction, made) ?? GridMember(stack, at, made) ?? GridCells(stack, at, made);

            if (NullableBox(instruction, made) is { } boxing)
            {
                instruction.OpCode = CilOpCodes.Call;
                instruction.Operand = boxing;
                continue;
            }

            replacement ??= SequenceCall(stack, at, made) ?? Rebound(instruction.Operand, made);
            if (replacement is not null) instruction.Operand = replacement;
        }

        if (_nullables && made is not null) RefuseUnframed(body);
        _frameworkSpans = false;
    }

    // Engine code takes the owned span in signatures and module members.
    private bool ExchangesSpans(MethodDefinition method, CilMethodBody body)
    {
        return NamesSpan(method.Signature)
               || body.Instructions.Any(instruction => instruction.Operand switch
               {
                   IMethodDescriptor called when OwnDefinitions.FindMethod(called) is not null =>
                       NamesSpan(called.Signature),
                   IFieldDescriptor { Signature.FieldType: var field, DeclaringType: var owner }
                       when DeclaredHere(owner) => NamesSpan(field),
                   _ => false
               });
    }

    private bool DeclaredHere(ITypeDescriptor? type)
    {
        var defined = type switch
        {
            TypeDefinition definition => definition,
            TypeSpecification { Signature: GenericInstanceTypeSignature { GenericType: TypeDefinition generic } } =>
                generic,
            _ => null
        };

        return defined is not null && ReferenceEquals(defined.DeclaringModule, _module);
    }

    private static bool NamesSpan(MethodSignature? signature)
    {
        return signature is not null && (NamesSpan(signature.ReturnType) || signature.ParameterTypes.Any(NamesSpan));
    }

    private static bool NamesSpan(TypeSignature type)
    {
        return type.IsSpan() || type.IsReadOnlySpan() || type switch
        {
            GenericInstanceTypeSignature generic => generic.TypeArguments.Any(NamesSpan),
            TypeSpecificationSignature wrapper => NamesSpan(wrapper.BaseType),
            _ => false
        };
    }

    // A null nullable boxes to null.
    private MethodDefinition? NullableBox(CilInstruction instruction, ClonedType? made)
    {
        if (!_nullables
            || instruction.OpCode.Code is not (CilCode.Box or CilCode.Unbox_Any)
            || instruction.Operand is not TypeSpecification { Signature: GenericInstanceTypeSignature generic }
            || !FrameworkNullables.IsNullable(generic))
            return null;

        var effective = made is null ? generic : generic.InstantiateGenericTypes(made.Context);
        if (MapType(effective) is not TypeDefOrRefSignature { Type: TypeDefinition clone }) return null;

        var name = instruction.OpCode.Code == CilCode.Box ? "Box" : "Unbox";

        return clone.Methods.First(method => method.Name == name);
    }

    private object? StructCall(CilInstruction prefix, CilInstruction call, ClonedType? made)
    {
        if (prefix.OpCode.Code != CilCode.Constrained || call.OpCode.Code != CilCode.Callvirt) return null;
        if (prefix.Operand is not TypeDefinition { IsValueType: true, IsEnum: false } target
            || !ReferenceEquals(target.DeclaringModule, _module))
            return null;

        if (call.Operand is not MemberReference { Signature: MethodSignature signature } reference
            || reference.DeclaringType?.FullName is not { } owner)
            return null;

        if (owner != "System.IDisposable" && owner != "System.Object"
            && !owner.StartsWith("System.IEquatable`1", StringComparison.Ordinal)
            && !owner.StartsWith("System.IComparable`1", StringComparison.Ordinal))
            return null;

        TypeSignature[] parameters = [.. signature.ParameterTypes.Select(parameter => Mapped(parameter, made))];

        var wanted = MethodSignature.CreateInstance(Mapped(signature.ReturnType, made), parameters);

        if (owner == "System.Object" && reference.Name == "ToString") return TextOf(target, wanted);

        if (owner.StartsWith("System.IComparable`1", StringComparison.Ordinal) && reference.Name == "CompareTo")
            return Own(target, reference.Name, wanted) ?? Unordered(target, wanted);

        return Own(target, reference.Name, wanted);
    }

    private TypeSignature? ArgumentType(StackProducers stack, int at, ClonedType? made, int depth = 0)
    {
        return stack.Find(at, depth) is { } producer && StackProducers.TypeOf(producer, stack.Body) is { } type
            ? Mapped(type, made)
            : null;
    }

    private MethodDefinition? GridMember(StackProducers stack, int at, ClonedType? made)
    {
        var call = stack.Body.Instructions[at];
        if (!_grids
            || call.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)
            || call.Operand is not MemberReference { Signature: MethodSignature signature } reference
            || reference.DeclaringType?.IsTypeOf("System", "Array") != true)
            return null;

        if (ArgumentType(stack, at, made, signature.ParameterTypes.Count) is not TypeDefOrRefSignature { Type: TypeDefinition clone }
            || !IsGrid(clone))
            return null;

        TypeSignature[] parameters = [.. signature.ParameterTypes.Select(parameter => Mapped(parameter, made))];

        return Own(clone, reference.Name, MethodSignature.CreateInstance(Mapped(signature.ReturnType, made), parameters));
    }

    // A grid cast to its own element type is the sequence of its cells.
    private MethodDefinition? GridCells(StackProducers stack, int at, ClonedType? made)
    {
        var call = stack.Body.Instructions[at];
        if (!_grids
            || call.OpCode.Code != CilCode.Call
            || call.Operand is not IMethodDescriptor callee
            || RectangularArrays.CastElement(callee) is not { } wanted
            || ArgumentType(stack, at, made) is not TypeDefOrRefSignature { Type: TypeDefinition clone }
            || !IsGrid(clone))
            return null;

        return clone.Methods.FirstOrDefault(method => method is
        {
            Name.Value: nameof(CustomGrid<int>.Cells),
            Signature.ReturnType: GenericInstanceTypeSignature { TypeArguments: [var element] }
        } && SignatureComparer.Default.Equals(element, Mapped(wanted, made)));
    }

    private bool IsGrid(TypeDefinition clone)
    {
        return _byClone.TryGetValue(clone, out var cloned) && ReferenceEquals(cloned.Open, _templateClones.GetValueOrDefault(GridKey));
    }

    private MethodDefinition? Own(TypeDefinition target, Utf8String? name, MethodSignature signature)
    {
        ((IMethodDescriptor)new MemberReference(target, name, signature)).Resolve(_module.RuntimeContext, out var definition);

        return definition is not null && ReferenceEquals(definition.DeclaringType, target) ? definition : null;
    }

    private void RewriteSignature(MethodDefinition method)
    {
        if (method.Signature is not { } signature) return;

        var changed = false;
        var returned = KeepsSignature(method, signature.ReturnType)
            ? signature.ReturnType
            : MapType(signature.ReturnType);
        if (!ReferenceEquals(returned, signature.ReturnType))
        {
            signature.ReturnType = returned;
            changed = true;
        }

        for (var i = 0; i < signature.ParameterTypes.Count; i++)
        {
            var parameter = signature.ParameterTypes[i];
            var mapped = KeepsSignature(method, parameter) ? parameter : MapType(parameter);
            if (ReferenceEquals(mapped, parameter)) continue;

            signature.ParameterTypes[i] = mapped;
            changed = true;
        }

        if (changed) method.Parameters.PullUpdatesFromMethodSignature();
    }

    private object? Rebound(object? operand, ClonedType? made)
    {
        switch (operand)
        {
            case TypeSpecification { Signature: { } signature }:
                var mapped = Mapped(signature, made);

                return Changed(signature, mapped) ? Define(mapped) : null;

            case MemberReference reference:
                return Member(reference, made);

            case MethodSpecification specification:
                return Specified(specification, made);

            default:
                return null;
        }
    }

    private object? Member(MemberReference reference, ClonedType? made)
    {
        if (reference.Parent is not TypeSpecification { Signature: { } declared }) return null;

        var effective = made is null ? declared : declared.InstantiateGenericTypes(made.Context);
        var mapped = MapType(effective);
        if (!Changed(declared, mapped)) return null;

        if (effective is GenericInstanceTypeSignature generic
            && mapped is TypeDefOrRefSignature { Type: TypeDefinition clone }
            && _byClone.ContainsKey(clone))
            return MemberOf(clone, reference, generic) ?? Unrebuilt(clone, reference);

        if (effective is ArrayTypeSignature
            && mapped is TypeDefOrRefSignature { Type: TypeDefinition grid }
            && IsGrid(grid)
            && reference.Signature is MethodSignature gridSignature)
        {
            TypeSignature[] gridParameters = [.. gridSignature.ParameterTypes.Select(parameter => Mapped(parameter, made))];

            return Own(grid, reference.Name, MethodSignature.CreateInstance(
                Mapped(gridSignature.ReturnType, made), gridParameters));
        }

        return new MemberReference(Define(mapped), reference.Name, reference.Signature as MemberSignature);
    }

    // A member missing from a rebuilt type is refused in engine bodies because framework code cannot read the object.
    // Kept bodies keep the member. Template members are checked only if they survive pruning.
    private object? Unrebuilt(TypeDefinition clone, MemberReference reference)
    {
        if (reference.Signature is not MethodSignature || _rewritten is null || _kept.Contains(_rewritten)) return null;

        var refusal = $"{_rewritten.FullName} calls {reference.FullName} but the {clone.Name} that this build rebuilds "
                      + "its type as has no such member. The framework's member would be passed an object of a type "
                      + "the program no longer holds.";
        if (!IsInTemplateClone(_rewritten)) throw new NotSupportedException(refusal);

        _unrebuilt.TryAdd(_rewritten, refusal);
        return null;
    }

    private bool IsInTemplateClone(MethodDefinition method)
    {
        for (var type = method.DeclaringType; type is not null; type = type.DeclaringType)
            if (_byClone.TryGetValue(type, out var made) && _templates.Contains(made.Open))
                return true;

        return false;
    }

    // A pruned member has no declaring type.
    private void RefuseUnrebuilt()
    {
        foreach (var (method, refusal) in _unrebuilt)
            if (method.DeclaringType is not null)
                throw new NotSupportedException(refusal);
    }

    private object? MemberOf(TypeDefinition clone, MemberReference reference, GenericInstanceTypeSignature generic)
    {
        if (reference.Signature is FieldSignature)
            return clone.Fields.FirstOrDefault(field => field.Name == reference.Name);

        if (reference.Signature is not MethodSignature wanted) return null;

        List<MethodDefinition> candidates =
        [
            .. clone.Methods.Where(method => method.Name == reference.Name
                                             && method.Signature is { } signature
                                             && signature.HasThis == wanted.HasThis
                                             && signature.GenericParameterCount == wanted.GenericParameterCount
                                             && signature.ParameterTypes.Count == wanted.ParameterTypes.Count)
        ];
        if (candidates.Count == 0) return null;

        if (candidates.Count == 1 && reference.Name != ".ctor" && !wanted.ParameterTypes.Any(IsInterfaceType))
            return candidates[0];

        foreach (var candidate in candidates)
            if (Matches(candidate.Signature!, wanted, generic))
                return candidate;

        return null;
    }

    private static bool IsInterfaceType(TypeSignature parameter)
    {
        return parameter is GenericInstanceTypeSignature generic
               && generic.GenericType.Namespace == "System.Collections.Generic"
               && generic.GenericType.Name?.ToString() is { Length: > 1 } name && name[0] == 'I' && char.IsUpper(name[1]);
    }

    private bool Matches(MethodSignature actual, MethodSignature wanted, GenericInstanceTypeSignature generic)
    {
        for (var i = 0; i < wanted.ParameterTypes.Count; i++)
        {
            var expected = MapType(wanted.ParameterTypes[i].InstantiateGenericTypes(GenericContext.FromType(generic)));
            if (!SignatureComparer.Default.Equals(expected, MapType(actual.ParameterTypes[i]))) return false;
        }

        return true;
    }

    private object? Specified(MethodSpecification specification, ClonedType? made)
    {
        if (specification.Method is not { } method || specification.Signature is not { } signature) return null;
        if (OwnedQuery(method, signature, made) is { } query) return query;

        var replaced = method is MemberReference reference ? Member(reference, made) as IMethodDefOrRef : null;

        var changed = false;
        List<TypeSignature> arguments = [];
        foreach (var argument in signature.TypeArguments)
        {
            var mapped = KeepsArgument(specification, argument) ? argument : Mapped(argument, made);
            changed |= Changed(argument, mapped);
            arguments.Add(mapped);
        }

        if (method is MethodDefinition open
            && Specialized(open, SpecializedArguments(signature, arguments, made)) is { } concrete)
            return concrete;

        if (replaced is null && !changed) return null;

        return new MethodSpecification(replaced ?? method, new GenericInstanceMethodSignature(arguments));
    }

    // Only the engine can write the elements as text.
    private bool IsStructJoin(MemberReference reference, GenericInstanceMethodSignature instance, ClonedType? made)
    {
        return reference.DeclaringType?.IsTypeOf("System", "String") == true
               && reference.Name == "Join"
               && instance.TypeArguments is [var element]
               && _elements.IsStruct(Mapped(element, made));
    }

    // Operators over engine sequences, string joins, projections into engine structs and array members over program
    // types use the owned member with the same name and parameters if the template has one.
    private MethodDefinition? OwnedQuery(IMethodDefOrRef method, GenericInstanceMethodSignature instance,
        ClonedType? made)
    {
        if (method is not MemberReference { Signature: MethodSignature { HasThis: false } declared } reference)
            return null;

        var query = reference.DeclaringType?.IsTypeOf("System.Linq", "Enumerable") == true
                    || IsStructJoin(reference, instance, made);
        var array = reference.DeclaringType?.IsTypeOf("System", "Array") == true && instance.TypeArguments.Count == 1;
        var extensions = reference.DeclaringType?.IsTypeOf("System.Collections.Generic", "CollectionExtensions") == true
                         && instance.TypeArguments.Count == 2;
        var tuple = (reference.DeclaringType?.IsTypeOf("System", "TupleExtensions") == true
                     || (reference.DeclaringType?.IsTypeOf("System", "Tuple") == true && reference.Name == "Create"))
                    && instance.TypeArguments.Count is 2 or 3;
        if (!query && !array && !extensions && !tuple) return null;

        // A dictionary extension uses the owned dictionary if either argument makes the dictionary the engine's.
        List<TypeSignature> arguments = [.. instance.TypeArguments.Select(argument => Mapped(argument, made))];
        var wanted = declared.InstantiateGenericTypes(new GenericContext(null, instance));
        var framework = made is null ? wanted.ReturnType : wanted.ReturnType.InstantiateGenericTypes(made.Context);
        var rebuiltResult = Changed(framework, MapType(framework));
        // A tuple class's factory and extensions use the owned tuple when the build rebuilds it.
        var template = tuple
            ? (rebuiltResult || Changed(wanted.ParameterTypes[0], Mapped(wanted.ParameterTypes[0], made))
                ? Frameworks.First(entry => entry.Framework == $"System.Tuple`{arguments.Count}").Template
                : null)
            : array
            ? (_elements.Places(arguments[0], ElementRole.ArrayMembers) ? typeof(CustomArrayRoutines<>) : null)
            : extensions
                ? (arguments.Any(argument => _elements.Places(argument, ElementRole.Collection))
                    ? typeof(CustomCollectionExtensions<,>)
                    : null)
                : QueryTemplates.For(reference.Name?.ToString() ?? string.Empty, arguments.Count,
                    _elements.Places(arguments[0], ElementRole.Collection),
                    arguments.Count > 1 && _elements.Places(arguments[^1], ElementRole.QueryResult), rebuiltResult);
        if (template is null) return null;

        if (_templateClones.Count == 0) CloneTemplates();

        var key = Templates.First(entry => entry.Template == template).Framework;
        var rebuilt = new GenericInstanceTypeSignature(_templateClones[key], false, [.. arguments]);
        if (!Wanted(rebuilt, out var open) || Instance(rebuilt, open) is not { } owned) return null;

        MethodDefinition? Static(TypeDefinition type)
        {
            return type.Methods.FirstOrDefault(candidate =>
                candidate is { IsStatic: true, Signature: { } signature }
                && candidate.Name == reference.Name
                && signature.ParameterTypes.Count == wanted.ParameterTypes.Count
                && signature.ParameterTypes.Zip(wanted.ParameterTypes).All(pair =>
                    SignatureComparer.Default.Equals(pair.First, QueriedSequence(Mapped(pair.Second, made)))));
        }

        var result = array ? TemplateClone(Mapped(wanted.ReturnType, made)) : null;
        var found = (result is null ? null : Static(result)) ?? Static(owned.Clone);

        // An owned operator that returns an engine type needs the framework's result type to be rebuilt too. Queries
        // over arrays are exempt.
        if (!array && arguments[0] is not SzArrayTypeSignature
            && found?.Signature?.ReturnType is TypeDefOrRefSignature { Type: TypeDefinition returned }
            && _byClone.ContainsKey(returned)
            && !rebuiltResult)
            found = null;
        if (found is not null && !array && arguments[0] is SzArrayTypeSignature)
            _frameworkQueries.TryAdd(found,
                new MethodSpecification(reference, new GenericInstanceMethodSignature([.. arguments])));

        // The host has neither program structs nor program delegates. Arrays and groups may be the host's and stay with
        // the framework.
        if (found is null && !array && (_elements.IsStruct(arguments[0]) || _elements.IsDelegate(arguments[0])))
            throw new NotSupportedException(
                $"{reference.FullName} is a query over '{arguments[0].FullName}' and only the engine holds its "
                + "elements. No owned query operator implements it.");

        return found;
    }

    private TypeDefinition? TemplateClone(TypeSignature signature)
    {
        return signature is TypeDefOrRefSignature { Type: TypeDefinition clone }
               && _byClone.TryGetValue(clone, out var made) && _templates.Contains(made.Open)
            ? clone
            : null;
    }

    private TypeSignature Mapped(TypeSignature signature, ClonedType? made)
    {
        return MapType(made is null ? signature : signature.InstantiateGenericTypes(made.Context));
    }

    private static bool Changed(TypeSignature original, TypeSignature mapped)
    {
        return !SignatureComparer.Default.Equals(original, mapped);
    }

    private static ITypeDefOrRef Define(TypeSignature signature)
    {
        return signature is TypeDefOrRefSignature { Type: { } type } ? type : signature.ToTypeDefOrRef();
    }

    // A nested type such as `Maybe<T>.Some` that redeclares its generic class's parameters maps to the same-named type
    // nested in the class's clone.
    private TypeSignature? NestedClone(GenericInstanceTypeSignature generic)
    {
        if (generic.GenericType is not TypeDefinition { DeclaringType: { } outer } nested
            || !ReferenceEquals(nested.DeclaringModule, _module)
            || outer.GenericParameters.Count != generic.TypeArguments.Count
            || nested.GenericParameters.Count != generic.TypeArguments.Count)
            return null;

        var enclosing = new GenericInstanceTypeSignature(outer, outer.IsValueType, [.. generic.TypeArguments]);

        return MapType(enclosing) is TypeDefOrRefSignature { Type: TypeDefinition clone }
               && !ReferenceEquals(clone, outer)
               && clone.NestedTypes.FirstOrDefault(inner => inner.Name == nested.Name) is { } specialized
            ? specialized.ToTypeSignature(nested.IsValueType)
            : null;
    }

    private TypeSignature MapType(TypeSignature signature)
    {
        switch (signature)
        {
            // A tuple passed to the framework stays the framework's and so does every tuple inside it.
            case GenericInstanceTypeSignature generic when generic.FullName is { } name && _crossingTuples.Contains(name):
                return generic;

            // A framework generic whose objects are the host's keeps the framework's nullable.
            case GenericInstanceTypeSignature generic
                when _nullables && generic.TypeArguments.Any(FrameworkNullables.IsNullable)
                                && FrameworkNullables.KeepsNullable(generic, _crossingDelegates):
                return KeptOver(generic);

            case GenericInstanceTypeSignature generic:
                List<TypeSignature> arguments = [.. generic.TypeArguments.Select(MapType)];
                var differs = false;
                for (var i = 0; i < arguments.Count; i++)
                    differs |= !ReferenceEquals(arguments[i], generic.TypeArguments[i]);

                var rebuilt = differs
                    ? new GenericInstanceTypeSignature(generic.GenericType, generic.IsValueType, [.. arguments])
                    : generic;
                if (HeldTask(rebuilt) is { } held) return held;

                if (Wanted(rebuilt, out var open) && Instance(rebuilt, open) is { } made)
                    return made.Clone.ToTypeSignature(open.IsValueType);

                return NestedClone(rebuilt) ?? rebuilt;

            case ArrayTypeSignature rectangular when _grids && RectangularArrays.IsGrid(rectangular):
                return GridOf(rectangular);

            case SzArrayTypeSignature array:
                return Wrapped(array, array.BaseType, static (_, element) => new SzArrayTypeSignature(element));

            case ArrayTypeSignature shaped:
                return Wrapped(shaped, shaped.BaseType,
                    static (original, element) =>
                        new ArrayTypeSignature(element, [.. ((ArrayTypeSignature)original).Dimensions]));

            case ByReferenceTypeSignature reference:
                return Wrapped(reference, reference.BaseType, static (_, element) => new ByReferenceTypeSignature(element));

            case PointerTypeSignature pointer:
                return Wrapped(pointer, pointer.BaseType, static (_, element) => new PointerTypeSignature(element));

            case PinnedTypeSignature pinned:
                return Wrapped(pinned, pinned.BaseType, static (_, element) => new PinnedTypeSignature(element));

            case BoxedTypeSignature boxed:
                return Wrapped(boxed, boxed.BaseType, static (_, element) => new BoxedTypeSignature(element));

            case CustomModifierTypeSignature modifier:
                return Wrapped(modifier, modifier.BaseType,
                    static (original, element) =>
                    {
                        var kept = (CustomModifierTypeSignature)original;

                        return new CustomModifierTypeSignature(kept.ModifierType, kept.IsRequired, element);
                    });

            default:
                return signature;
        }
    }

    private TypeSignature GridOf(ArrayTypeSignature array)
    {
        if (_templateClones.Count == 0) CloneTemplates();

        var element = MapType(array.BaseType);
        var rebuilt = new GenericInstanceTypeSignature(_templateClones[GridKey], false, [element]);

        return Wanted(rebuilt, out var open) && Instance(rebuilt, open) is { } made
            ? made.Clone.ToTypeSignature()
            : array;
    }

    private TypeSignature Wrapped(
        TypeSignature original, TypeSignature element, Func<TypeSignature, TypeSignature, TypeSignature> wrap)
    {
        var mapped = MapType(element);

        return ReferenceEquals(mapped, element) ? original : wrap(original, mapped);
    }

    private ClonedType? Instance(GenericInstanceTypeSignature generic, TypeDefinition open)
    {
        var key = $"{open.FullName}<{string.Join(',', generic.TypeArguments.Select(argument => argument.FullName))}>";
        if (_made.TryGetValue(key, out var known)) return known;

        ClonedType? made = null;
        try
        {
            var instantiation = new Instantiation(open, [.. generic.TypeArguments]);
            var clone = GenericTypeSpecializer.Specialize(instantiation);
            clone.Name = Named(open);
            clone.Namespace = open.Namespace;

            // The clone stays nested in the same owner to keep access to its private members.
            if (open.DeclaringType is { } owner)
                owner.NestedTypes.Add(clone);
            else
                _module.TopLevelTypes.Add(clone);
            if (clone.MetadataToken.Rid == 0) _module.TokenAllocator.AssignNextAvailableToken(clone);

            if (_templates.Contains(open) && generic.TypeArguments.Count > 0)
            {
                FitKey(clone, generic.TypeArguments[0]);
                FitText(clone, generic.TypeArguments[0]);
                FitComparer(clone, generic.TypeArguments[0]);
                FitOrder(clone, generic.TypeArguments[0]);
                FitClassComparer(clone, generic.TypeArguments[0]);
                FitCount(clone, generic.TypeArguments[0]);
            }

            if (ReferenceEquals(open, _templateClones.GetValueOrDefault(GroupingName))
                || ReferenceEquals(open, _templateClones.GetValueOrDefault(GroupKey)))
                _elements.AddGrouping(clone);

            made = new ClonedType(clone, open, instantiation);
            _made[key] = made;
            _opens.Add(open);

            List<TypeDefinition> family = [.. new[] { clone }.SelfAndNested()];
            foreach (var member in family)
            {
                _byClone[member] = made;
                _pending.Enqueue(member);
            }

            // Signatures name clones from the start because callers look members up by signature before the clone is
            // processed. The clone must be registered first.
            var outer = _hostFacing;
            _hostFacing = IsHostFacing(clone);
            try
            {
                foreach (var method in family.SelectMany(member => member.Methods))
                    RewriteSignature(method);
            }
            finally
            {
                _hostFacing = outer;
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException
                                              or NotSupportedException)
        {
            made = null;
        }

        _made[key] = made;

        return made;
    }

    private void FitKey(TypeDefinition clone, TypeSignature key)
    {
        if (clone.Methods.FirstOrDefault(method => method.Name == "CheckKey")?.CilMethodBody is { } check)
        {
            var il = check.Instructions;
            il.Clear();
            if (key.IsValueType)
            {
                il.Add(CilOpCodes.Ret);
            }
            else
            {
                var constructor = _module.DefaultImporter.ImportMethod(
                    typeof(ArgumentNullException).GetConstructor([typeof(string)])!);
                var present = new CilInstructionLabel();
                il.Add(CilOpCodes.Ldarg_0);
                il.Add(CilOpCodes.Brtrue, present);
                il.Add(CilOpCodes.Ldstr, "key");
                il.Add(CilOpCodes.Newobj, constructor);
                il.Add(CilOpCodes.Throw);
                present.Instruction = il.Add(CilOpCodes.Ret);
            }
        }

        if (!key.IsValueType
            && clone.Methods.FirstOrDefault(method => method.Name == "KeyText")?.CilMethodBody is { } text)
        {
            text.Instructions.Clear();
            text.Instructions.Add(key.IsTypeOf("System", "String") ? CilOpCodes.Ldarg_0 : CilOpCodes.Ldnull);
            text.Instructions.Add(CilOpCodes.Ret);
        }
    }

    private void FitCount(TypeDefinition clone, TypeSignature element)
    {
        if (!_elements.IsStruct(element) || Declared(clone, "Counts")?.CilMethodBody is not { } body) return;

        var contract = _templateClones[EnumeratorName];
        var walker = new GenericInstanceTypeSignature(contract, false, [element]);
        if (Instance(walker, contract) is not { } made || Declared(made.Clone, ReportsCountName) is not { } ask) return;

        body.Instructions.Clear();
        body.Instructions.Add(CilOpCodes.Ldarg_0);
        body.Instructions.Add(CilOpCodes.Callvirt, ask);
        body.Instructions.Add(CilOpCodes.Ret);
    }

    private static void FitText(TypeDefinition clone, TypeSignature element)
    {
        if (clone.Methods.FirstOrDefault(method => method.Name == "ComparisonText")?.CilMethodBody is not { } text) return;

        text.Instructions.Clear();
        text.Instructions.Add(CilOpCodes.Ldstr, $"System.Comparison`1[{RuntimeName(element)}]");
        text.Instructions.Add(CilOpCodes.Ret);
    }

    private MethodDefinition? TextOf(TypeDefinition target, MethodSignature signature)
    {
        if (Own(target, "ToString", signature) is { } declared) return declared;

        if (_byClone.ContainsKey(target) || target.GenericParameters.Count > 0) return null;

        var text = new MethodDefinition(
            "ToString",
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.Virtual,
            signature);
        text.CilMethodBody = new CilMethodBody();
        text.CilMethodBody.Instructions.Add(CilOpCodes.Ldstr, target.FullName.Replace('/', '+'));
        text.CilMethodBody.Instructions.Add(CilOpCodes.Ret);
        target.Methods.Add(text);

        return text;
    }

    private MethodDefinition? Unordered(TypeDefinition target, MethodSignature signature)
    {
        if (_byClone.ContainsKey(target) || target.GenericParameters.Count > 0) return null;

        var constructor = _module.DefaultImporter.ImportMethod(
            typeof(ArgumentException).GetConstructor([typeof(string)])!);
        var compare = new MethodDefinition(
            "CompareTo",
            MethodAttributes.Public | MethodAttributes.HideBySig,
            signature);
        compare.CilMethodBody = new CilMethodBody();
        compare.CilMethodBody.Instructions.Add(CilOpCodes.Ldstr, "At least one object must implement IComparable.");
        compare.CilMethodBody.Instructions.Add(CilOpCodes.Newobj, constructor);
        compare.CilMethodBody.Instructions.Add(CilOpCodes.Throw);
        target.Methods.Add(compare);

        return compare;
    }

    private string Named(TypeDefinition open)
    {
        var stem = open.Name?.ToString() ?? "Type";
        var tick = stem.IndexOf('`');
        if (tick > 0) stem = stem[..tick];

        string candidate;
        do
        {
            candidate = $"{stem}_{++_serial}";
        } while (!_taken.Add($"{open.Namespace}.{candidate}"));

        return candidate;
    }

    private static bool OverridesObjectMember(MethodDefinition method)
    {
        return method is { IsVirtual: true, IsNewSlot: false, IsStatic: false }
               && (method.Name?.ToString(), method.Parameters.Count) is ("Equals", 1) or ("GetHashCode", 0)
                   or ("ToString", 0);
    }

    private void PruneUnused()
    {
        HashSet<TypeDefinition> owned = new(ReferenceEqualityComparer.Instance);
        foreach (var (clone, made) in _byClone)
            if (_templates.Contains(made.Open))
                owned.Add(clone);

        if (owned.Count == 0) return;

        HashSet<MethodDefinition> used = new(ReferenceEqualityComparer.Instance);
        Queue<MethodDefinition> reached = new();

        void Use(MethodDefinition method)
        {
            if (!used.Add(method)) return;

            reached.Enqueue(method);
            if (method is { IsConstructor: true, IsStatic: false } && method.DeclaringType is { } whole
                && (IsWalker(whole) || IsView(whole)))
                foreach (var sibling in whole.Methods)
                    Use(sibling);

            // Overrides of Object's members are kept on constructed classes because no call names them.
            if (method is { IsConstructor: true, IsStatic: false }
                && method.DeclaringType is { IsValueType: false } made)
                foreach (var sibling in made.Methods)
                    if (OverridesObjectMember(sibling))
                        Use(sibling);

            if (method.DeclaringType is not { IsInterface: true } contract) return;

            foreach (var implementer in owned)
                if (Realizes(implementer, contract) && !IsWalker(implementer)
                    && !(IsSequenceInterface(contract) && IsCollection(implementer) && !_sequenced.Contains(implementer)))
                    foreach (var filler in implementer.Methods)
                        if (Fills(filler, method))
                            Use(filler);
        }

        // A generic method may call any member of an implemented framework interface on a clone passed as its type
        // argument.
        void UseInterfaceMembers(TypeDefinition clone)
        {
            foreach (var contract in clone.Interfaces.Select(one => one.Interface?.ResolveDefinition()))
                if (contract is not null && !ReferenceEquals(contract.DeclaringModule, _module))
                    foreach (var wanted in contract.Methods)
                    foreach (var filler in clone.Methods)
                        if (Fills(filler, wanted))
                            Use(filler);
        }

        // Calls on a box are rebound before this runs. Boxes made only to be written as text are rewritten later.
        void Boxed(TypeDefinition clone)
        {
            foreach (var method in clone.Methods)
                if (OwnObjectTextRewrite.IsOwnText(method))
                    Use(method);
        }

        void Mark(CilMethodBody body)
        {
            foreach (var instruction in body.Instructions)
                if (instruction.Operand is MethodDefinition { DeclaringType: { } declaring } method
                    && owned.Contains(declaring))
                    Use(method);
                else if (instruction is { OpCode.Code: CilCode.Box, Operand: TypeDefinition boxed }
                         && owned.Contains(boxed))
                    Boxed(boxed);
                else if (instruction.Operand is MethodSpecification { Signature: { } instance })
                    foreach (var argument in instance.TypeArguments)
                        if (argument is TypeDefOrRefSignature { Type: TypeDefinition passed } && owned.Contains(passed))
                            UseInterfaceMembers(passed);
        }

        foreach (var type in _module.GetAllTypes())
        {
            if (owned.Contains(type) || _opens.Contains(type)) continue;

            foreach (var method in type.Methods)
                if (method.CilMethodBody is { } body)
                    Mark(body);
        }

        // A collection passed as a sequence is walked through members no body names. An uncalled contract member is
        // kept as a refusal to stop elements being compared without equality.
        foreach (var clone in _sequenced)
            if (owned.Contains(clone) && IsCollection(clone))
                foreach (var implementation in clone.MethodImplementations)
                    if (implementation.Body is MethodDefinition body && !IsWrittenContractMember(implementation))
                        Use(body);

        while (reached.Count > 0)
            if (reached.Dequeue().CilMethodBody is { } body)
                Mark(body);

        foreach (var clone in _sequenced)
            if (owned.Contains(clone) && IsCollection(clone))
                foreach (var implementation in clone.MethodImplementations)
                    if (implementation.Body is MethodDefinition body && IsWrittenContractMember(implementation)
                                                                     && used.Add(body))
                        body.CilMethodBody = Refusal();

        foreach (var clone in owned)
        {
            foreach (var method in clone.Methods.ToList())
                if (!used.Contains(method) && !IsSequenceInterface(clone) && !IsOrderInterface(clone))
                    clone.Methods.Remove(method);

            if (IsCollection(clone) && !_sequenced.Contains(clone)) DropSequences(clone);

            _opens.Add(clone);
        }

        if (_sequenced.Any(IsMapFamily)) ReleaseEmptied(owned);
    }

    // A member that no body names, no dispatch reaches and no property or event uses is removed along with what only it
    // named.
    private void PruneUnnamed()
    {
        List<TypeDefinition> clones =
            [.. _byClone.Where(pair => !_templates.Contains(pair.Value.Open)).Select(pair => pair.Key).Distinct()];
        if (clones.Count == 0) return;

        bool dropped;
        do
        {
            HashSet<MethodDefinition> named = new(ReferenceEqualityComparer.Instance);
            foreach (var type in _module.GetAllTypes())
            foreach (var method in type.Methods)
                if (method.CilMethodBody is { } body)
                    foreach (var instruction in body.Instructions)
                        if (NamedMethod(instruction.Operand) is { } target && !ReferenceEquals(target, method))
                            named.Add(target);

            dropped = false;
            foreach (var clone in clones)
            foreach (var method in clone.Methods.ToList())
                if (method is { IsVirtual: false, IsSpecialName: false } or { IsConstructor: true, IsStatic: false }
                    && !named.Contains(method))
                {
                    clone.Methods.Remove(method);
                    dropped = true;
                }
        } while (dropped);
    }

    private static MethodDefinition? NamedMethod(object? operand)
    {
        return operand switch
        {
            MethodDefinition method => method,
            MethodSpecification { Method: MethodDefinition method } => method,
            _ => null
        };
    }

    private bool IsWrittenContractMember(MethodImplementation implementation)
    {
        return OwnDefinitions.FindMethod(implementation.Declaration)?.DeclaringType is { } contract
               && (IsCloneOf(contract, CollectionInterfaceName) || IsCloneOf(contract, ListInterfaceName)
                   || IsCloneOf(contract, DictionaryInterfaceName));
    }

    private CilMethodBody Refusal()
    {
        var body = new CilMethodBody();
        body.Instructions.Add(CilOpCodes.Newobj,
            _module.DefaultImporter.ImportMethod(typeof(NotSupportedException).GetConstructor(Type.EmptyTypes)!));
        body.Instructions.Add(CilOpCodes.Throw);

        return body;
    }

    private bool IsMapFamily(TypeDefinition clone)
    {
        return IsCloneOf(clone, DictionaryName) || IsCloneOf(clone, KeysName) || IsCloneOf(clone, ValuesName);
    }

    private void ReleaseEmptied(HashSet<TypeDefinition> owned)
    {
        HashSet<FieldDefinition> named = new(ReferenceEqualityComparer.Instance);
        foreach (var type in _module.GetAllTypes())
        foreach (var method in type.Methods)
            if (method.CilMethodBody is { } body)
                foreach (var instruction in body.Instructions)
                    if (instruction.Operand is FieldDefinition field)
                        named.Add(field);

        foreach (var clone in owned)
        {
            if (clone.Methods.Count > 0 || clone.IsValueType || clone.IsInterface) continue;

            foreach (var field in clone.Fields.Where(one => !one.IsStatic && !named.Contains(one)).ToList())
                clone.Fields.Remove(field);
        }
    }

    private void RemoveUnreached()
    {
        HashSet<TypeDefinition> kept = new(ReferenceEqualityComparer.Instance);
        bool grew;
        do
        {
            grew = false;
            foreach (var open in _opens)
                if (!kept.Contains(open) && Reached(open, kept))
                {
                    kept.Add(open);
                    grew = true;
                }
        } while (grew);

        foreach (var open in _opens.ToList())
        {
            if (kept.Contains(open)) continue;

            _module.TopLevelTypes.Remove(open);
            _opens.Remove(open);
        }
    }

    private bool Reached(TypeDefinition open, IReadOnlySet<TypeDefinition> kept)
    {
        foreach (var type in _module.GetAllTypes())
        {
            var top = type;
            while (top.DeclaringType is { } outer) top = outer;
            if (ReferenceEquals(top, open)) continue;
            if (_opens.Contains(top) && !kept.Contains(top)) continue;

            if (NamesType(type.BaseType, open)) return true;

            if (type.Interfaces.Any(implementation => NamesType(implementation.Interface, open))) return true;

            if (type.Fields.Any(field => field.Signature is { } signature && Names(signature.FieldType, open))) return true;

            foreach (var method in type.Methods)
            {
                if (method.Signature is { } signature && Names(signature, open)) return true;

                if (method.CilMethodBody is not { } body) continue;

                if (body.LocalVariables.Any(local => Names(local.VariableType, open))) return true;

                if (body.Instructions.Any(instruction => NamesOperand(instruction.Operand, open))) return true;
            }
        }

        return false;
    }

    private static bool NamesOperand(object? operand, TypeDefinition open)
    {
        return operand switch
        {
            ITypeDefOrRef type => NamesType(type, open),
            FieldDefinition field => ReferenceEquals(field.DeclaringType, open),
            MethodDefinition method => ReferenceEquals(method.DeclaringType, open),
            MemberReference reference => NamesType(reference.DeclaringType, open)
                                         || (reference.Signature is FieldSignature fieldSignature
                                             && Names(fieldSignature.FieldType, open))
                                         || (reference.Signature is MethodSignature methodSignature
                                             && Names(methodSignature, open)),
            MethodSpecification specification => NamesOperand(specification.Method, open)
                                                 || (specification.Signature?.TypeArguments.Any(
                                                     argument => Names(argument, open)) ?? false),
            _ => false
        };
    }

    private static bool NamesType(ITypeDefOrRef? type, TypeDefinition open)
    {
        return type switch
        {
            TypeDefinition definition => ReferenceEquals(definition, open),
            TypeSpecification { Signature: { } signature } => Names(signature, open),
            _ => false
        };
    }

    private static bool Names(MethodSignature signature, TypeDefinition open)
    {
        return Names(signature.ReturnType, open) || signature.ParameterTypes.Any(parameter => Names(parameter, open));
    }

    private static bool Names(TypeSignature signature, TypeDefinition open)
    {
        return signature switch
        {
            GenericInstanceTypeSignature generic => ReferenceEquals(generic.GenericType, open)
                                                    || generic.TypeArguments.Any(argument => Names(argument, open)),
            TypeDefOrRefSignature named => ReferenceEquals(named.Type, open),
            TypeSpecificationSignature wrapper => Names(wrapper.BaseType, open),
            _ => false
        };
    }

    private sealed class ClonedType
    {
        public ClonedType(TypeDefinition clone, TypeDefinition open, Instantiation instantiation)
        {
            Clone = clone;
            Open = open;
            Arguments = instantiation.TypeArgs;
            Context = instantiation.Context;
        }

        public TypeDefinition Clone { get; }

        public TypeDefinition Open { get; }

        public IReadOnlyList<TypeSignature> Arguments { get; }

        public GenericContext Context { get; }
    }
}
