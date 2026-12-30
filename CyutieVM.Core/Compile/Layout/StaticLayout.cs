using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Scheduling;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Memory;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile.Layout;

internal sealed partial class StaticLayout
{
    private readonly Dictionary<FieldDefinition, int> _cells;
    private readonly MemoryMap _memory;
    private readonly Dictionary<FieldDefinition, Value> _foldedStatics;
    private readonly IReadOnlyList<GuardedInitializer> _guardedInitializers;
    private readonly Dictionary<FieldDefinition, string> _left;
    private readonly CompileReads? _reads;
    private readonly int _totalCells;

    private StaticLayout(
        IReadOnlyList<FieldDefinition> fields,
        Dictionary<FieldDefinition, Value> folded,
        IReadOnlyList<GuardedInitializer> guarded,
        MemoryMap memory,
        IReadOnlyDictionary<FieldDefinition, ContestedStatic>? withheld = null,
        Dictionary<FieldDefinition, string>? left = null)
    {
        _memory = memory;
        _left = left ?? NewFieldMap<string>();

        // A static takes as many cells as an object field. A withheld static keeps its place without a cell to stop
        // later cells from moving.
        _cells = new Dictionary<FieldDefinition, int>(fields.Count, ReferenceEqualityComparer.Instance);
        var structs = new StructShapeResolver(
            static (instruction, reason) => new UnsupportedIlException(instruction, reason));
        var next = StaticBase;
        foreach (var field in fields)
        {
            if (withheld?.ContainsKey(field) != true) _cells[field] = next;
            next += TypeShapeBuilder.CellsOf(field, structs);
        }

        _totalCells = next - StaticBase;
        _foldedStatics = folded;
        _guardedInitializers = guarded;
    }

    private StaticLayout(StaticLayout read, CompileReads reads)
    {
        _cells = read._cells;
        _memory = read._memory;
        _foldedStatics = read._foldedStatics;
        _guardedInitializers = read._guardedInitializers;
        _left = read._left;
        _totalCells = read._totalCells;
        _reads = reads;
        AbandonedFor = read.AbandonedFor;
    }

    public static StaticLayout Empty { get; } = new([], NewFieldMap<Value>(), [], MemoryMap.Canonical);

    public static StaticLayout EmptyOver(MemoryMap memory)
    {
        return new StaticLayout([], NewFieldMap<Value>(), [], memory);
    }

    public int TotalCells => _reads?.Read(static sources => sources.Statics.TotalCells) ?? _totalCells;

    public MemoryMap Memory => _memory;

    /// <summary>Gets the type whose initializer made this module lose its cells or <c>null</c>.</summary>
    public string? AbandonedFor { get; private init; }

    /// <summary>Gets the first static cell. It is right above the call frame region.</summary>
    public int StaticBase => _memory.FrameCeiling;

    public int BumpPointerAddress => StaticBase + TotalCells;

    public int HeapBase => BumpPointerAddress + 1;

    /// <summary>Gets the types whose initializers need a guard in declaration order.</summary>
    public IReadOnlyList<GuardedInitializer> GuardedInitializers =>
        _reads?.Read(
            static sources => sources.Statics.GuardedInitializers,
            static guarded => string.Join("\n", guarded.Select(one => one.Cctor.FullName))) ?? _guardedInitializers;

    private static Dictionary<FieldDefinition, T> NewFieldMap<T>()
    {
        return new Dictionary<FieldDefinition, T>(ReferenceEqualityComparer.Instance);
    }

    public bool TryCell(FieldDefinition field, out int cell)
    {
        if (_reads is null) return _cells.TryGetValue(field, out cell);

        var result = _reads.Read(sources => sources.Statics.TryCell(field, out var one) ? one : (int?)null);
        cell = result ?? 0;

        return result is not null;
    }

    /// <summary>
    ///     Returns why a static of the module has no cell or <c>null</c> when it has one or was not seen.
    /// </summary>
    public string? GetNoCellReason(FieldDefinition field)
    {
        if (_reads is null) return _left.GetValueOrDefault(field);

        return _reads.Read(sources => sources.Statics.GetNoCellReason(field), static why => why ?? string.Empty);
    }

    /// <summary>Creates a view of this layout that records every query made of it.</summary>
    public StaticLayout Reading(CompileReads reads)
    {
        return new StaticLayout(this, reads);
    }

    /// <summary>
    ///     Assigns a cell to every static of <paramref name="module" /> that can be lowered. The order is by declaring
    ///     type and then by declaration.
    /// </summary>
    public static StaticLayout Build(ModuleDefinition module, MemoryMap memory)
    {
        return Build(module, null, memory);
    }

    /// <summary>Builds the layout and refuses to run <paramref name="refusedInitializers" />.</summary>
    public static StaticLayout Build(
        ModuleDefinition module,
        IReadOnlySet<MethodDefinition>? refusedInitializers,
        MemoryMap memory)
    {
        return Build(module, refusedInitializers, null, memory);
    }

    /// <summary>
    ///     Builds the layout without cells for the statics in <paramref name="contested" />. A kept method reads those
    ///     as CLR fields.
    /// </summary>
    public static StaticLayout Build(
        ModuleDefinition module,
        IReadOnlySet<MethodDefinition>? refusedInitializers,
        IReadOnlyDictionary<FieldDefinition, ContestedStatic>? contested,
        MemoryMap memory)
    {
        return Build(module, refusedInitializers, contested, null, memory);
    }

    /// <summary>
    ///     Builds the layout with <paramref name="owned" /> treated as statics this compile created. No store in the
    ///     module's IL can refer to them.
    /// </summary>
    public static StaticLayout Build(
        ModuleDefinition module,
        IReadOnlySet<MethodDefinition>? refusedInitializers,
        IReadOnlyDictionary<FieldDefinition, ContestedStatic>? contested,
        IReadOnlySet<FieldDefinition>? owned,
        MemoryMap memory)
    {
        // Folding must run first because a folded static gets no cell and no startup store.
        var folded = FoldImmutableStatics(module);

        var runnable = new List<MethodDefinition>();
        var unrunnable = new List<MethodDefinition>();
        foreach (var type in module.GetAllTypes())
        {
            if (type.GetStaticConstructor() is not { } cctor)
                continue;
            if (IsRunnableInitializer(type, cctor) && refusedInitializers?.Contains(cctor) != true)
                runnable.Add(cctor);
            else
                unrunnable.Add(cctor);
        }

        // The VM never runs an unrunnable initializer and the statics it writes get no cell. No static gets a cell if
        // that set cannot be computed. The startup sequence is still computed because initializers may have effects.
        var uninitializable = NewFieldMap<MethodDefinition>();
        var unattributable = false;
        string? abandonedFor = null;
        foreach (var cctor in unrunnable)
        {
            HashSet<FieldDefinition> written = new(ReferenceEqualityComparer.Instance);
            if (!TryGetStaticWrites(cctor, written))
            {
                unattributable = true;
                abandonedFor = cctor.DeclaringType?.FullName ?? cctor.FullName;
                break;
            }

            foreach (var field in written) uninitializable.TryAdd(field, cctor);
        }

        var runnableTypes = new HashSet<TypeDefinition>(
            runnable.Select(c => c.DeclaringType!), ReferenceEqualityComparer.Instance);

        var covered = new List<FieldDefinition>();
        var left = NewFieldMap<string>();
        foreach (var type in module.GetAllTypes())
        {
            if (type.GenericParameters.Count > 0)
            {
                foreach (var field in type.Fields.Where(field => field.IsStatic))
                    left[field] = "its type is generic and each instantiation holds its own static";

                continue;
            }

            // Statics of a type with a refused initializer stay zero.
            var initializer = type.GetStaticConstructor();
            var zeroedByRefusal = initializer is not null && !runnableTypes.Contains(type);

            foreach (var field in type.Fields)
            {
                if (!IsCoverable(field))
                {
                    if (field.IsStatic) left[field] = GetUncoverableReason(field);

                    continue;
                }

                // A static this compile created is exempt from the two rules above and from the module-wide abandon.
                if (owned?.Contains(field) == true)
                {
                    covered.Add(field);
                    continue;
                }

                if (folded.ContainsKey(field))
                    continue;

                if (unattributable)
                    left[field] = $"the initializer of '{abandonedFor}' writes a static no walk names and no static "
                                  + "can be trusted to start where the program left it";
                else if (zeroedByRefusal)
                    left[field] = "its type's initializer is not run before the entry because "
                                  + GetNotRunReason(type, initializer!, refusedInitializers);
                else if (uninitializable.TryGetValue(field, out var writer))
                    left[field] = $"'{writer.FullName}' writes it and is not run before the entry because "
                                  + GetNotRunReason(writer.DeclaringType!, writer, refusedInitializers);

                if (left.ContainsKey(field))
                    continue;

                covered.Add(field);
            }
        }

        HashSet<FieldDefinition> coveredSet = new(
            covered.Where(field => contested?.ContainsKey(field) != true), ReferenceEqualityComparer.Instance);
        foreach (var field in covered)
            if (!coveredSet.Contains(field))
                left[field] = contested![field].Account;

        // An initializer is left out if it only stores to folded or uncovered fields. Guarding it would have no effect.
        List<GuardedInitializer> guarded =
        [
            .. runnable.Where(c => HasStartupEffect(c, coveredSet))
                .Select(c => new GuardedInitializer(c.DeclaringType!, c))
        ];

        return new StaticLayout(covered, folded, guarded, memory, contested, left) { AbandonedFor = abandonedFor };
    }

    private static bool IsFieldAccess(CilCode code)
    {
        return code is CilCode.Ldsfld or CilCode.Stsfld or CilCode.Ldsflda
            or CilCode.Ldfld or CilCode.Stfld or CilCode.Ldflda;
    }

    private static string GetUncoverableReason(FieldDefinition field)
    {
        if (FrameworkTypes.IsThreadStatic(field)) return "it is thread static but this VM gives every thread one "
            + "static band";
        if (field.IsLiteral || field.HasFieldRva) return "it is a constant or data the image holds";

        return "its type is neither one cell nor a struct of the program's whose cells are known";
    }

    private static bool IsCoverable(FieldDefinition field)
    {
        return field is { IsStatic: true, IsLiteral: false, HasFieldRva: false }
               // Per-thread storage and per-program storage are one thing only while there is one thread.
               && !FrameworkTypes.IsThreadStatic(field)
               && field.Signature is { } signature
               && (IsOneCell(signature.FieldType) || IsKnownStruct(signature.FieldType));
    }

    // A struct's shape must be known to place the statics after it.
    private static bool IsKnownStruct(TypeSignature type)
    {
        if (StructFieldAccess.StructTypeOf(type) is null) return false;

        try
        {
            var structs = new StructShapeResolver(
                static (instruction, reason) => new UnsupportedIlException(instruction, reason));

            return structs.StructShapeOf(type) is { Size: > 0 };
        }
        catch (UnsupportedIlException)
        {
            return false;
        }
    }

    // An immutable host value takes one cell for its handle.
    private static bool IsOneCell(TypeSignature type)
    {
        if (CorLibScalars.Of(type) is not null || HostValueLocals.IsImmutableHostValue(type)) return true;

        return type switch
        {
            GenericInstanceTypeSignature { IsValueType: false } => true,
            ArrayBaseTypeSignature => true,
            TypeDefOrRefSignature { IsValueType: false } => true,
            TypeDefOrRefSignature { Type: var named } when named.EnumUnderlyingType() is { } underlying =>
                IsOneCell(underlying),
            CorLibTypeSignature
            {
                ElementType: ElementType.String
                or ElementType.Object
            } => true,
            _ => false
        };
    }

    public readonly record struct GuardedInitializer(TypeDefinition Type, MethodDefinition Cctor);
}
