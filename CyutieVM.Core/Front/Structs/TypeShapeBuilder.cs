using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Front.Cil;

namespace CyutieVM.Core.Front.Structs;

/// <summary>Builds a <see cref="TypeShape" /> from a class's metadata.</summary>
internal static class TypeShapeBuilder
{
    /// <summary>The dispatch vector entry for a slot whose most derived override is abstract.</summary>
    public const int UnresolvedAbstractSlot = -1;

    /// <summary>The dispatch vector entry for a slot whose concrete override kept a CLR body.</summary>
    public const int FallenOverrideSlot = -2;

    /// <summary>The dispatch vector entry for a header index the type fills nothing at.</summary>
    public const int UnfilledSlot = -3;

    public static TypeShape FromTypeDefinition(TypeDefinition type, int typeId)
    {
        return FromTypeDefinition(type, typeId, null);
    }

    public static TypeShape FromTypeDefinition(TypeDefinition type, int typeId,
        Func<MethodDefinition, int>? methodIndexOf)
    {
        // Explicit layout is not modelled because LiftAll calls this for every type. Each driver's FieldOffset refuses
        // such field accesses. Framework base cells come first and fields follow root first.
        var baseCells = FrameworkBaseState.CellsOf(type);
        (string, int)[] fields =
        [
            .. baseCells.Select(cell => (cell, 1)),
            .. InstanceFields(type).Select(field => (field.Key, field.Width))
        ];
        var name = type.Name?.ToString() ?? type.FullName;

        var plan = DispatchPlan.For(type);
        if (plan.HeaderOf(type) is not { } width)
        {
            var plain = new ObjectLayout(fields);

            return new TypeShape
            {
                TypeId = typeId,
                Name = name,
                Layout = plain,
                ReferenceCells = ReferenceCells.Of(type, baseCells, plain)
            };
        }

        var dispatchTargets = new int[width];
        Array.Fill(dispatchTargets, UnfilledSlot);
        foreach (var (_, impl, index) in plan.SlotsOf(type))
            dispatchTargets[index] = impl.IsAbstract
                ? UnresolvedAbstractSlot
                : (methodIndexOf ?? throw new InvalidOperationException(
                    $"'{name}' has a resolvable virtual slot ('{impl.Name}') but FromTypeDefinition was given no methodIndexOf resolver."))(
                    impl);

        var layout = ObjectLayout.Polymorphic(fields, width);

        return new TypeShape
        {
            TypeId = typeId,
            Name = name,
            Layout = layout,
            DispatchTargets = dispatchTargets,
            ReferenceCells = ReferenceCells.Of(type, baseCells, layout)
        };
    }

    /// <summary>Returns every instance field of an object of the type with the root level first.</summary>
    public static IReadOnlyList<(string Key, FieldDefinition Field, int Width)> InstanceFields(TypeDefinition type)
    {
        var structs = new StructShapeResolver(static (instruction, reason) => new UnsupportedIlException(instruction, reason));
        List<(string, FieldDefinition, int)> fields = [];
        foreach (var level in DispatchPlan.UserHierarchy(type))
        foreach (var field in level.Fields)
        {
            if (field.IsStatic) continue;

            var own = field.Name!.ToString();
            fields.Add((ReferenceEquals(level, type) ? own : $"{level.FullName}::{own}", field, CellsOf(field, structs)));
        }

        return fields;
    }

    /// <summary>
    ///     Returns how many cells a field spans. A program struct spans its size and anything else spans one.
    /// </summary>
    internal static int CellsOf(FieldDefinition field, StructShapeResolver structs)
    {
        if (field.Signature?.FieldType is not { } declared) return 1;

        try
        {
            return structs.StructShapeOf(declared)?.Size is { } size and > 0 ? size : 1;
        }
        catch (UnsupportedIlException)
        {
            return 1;
        }
    }

    /// <summary>
    ///     Returns <paramref name="type" />'s dispatch slots as introducing virtual, implementation and index.
    /// </summary>
    public static IReadOnlyList<(MethodDefinition Root, MethodDefinition Impl, int Index)> DispatchSlots(TypeDefinition type)
    {
        return DispatchPlan.For(type).SlotsOf(type);
    }
}
