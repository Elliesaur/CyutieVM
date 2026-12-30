using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Memory;

namespace CyutieVM.Core.Front.Structs;

internal sealed class StructShape
{
    private StructShape(IReadOnlyList<StructField> fields, int size)
    {
        Fields = fields;
        Size = size;
        // The flag is recursive because LeafFields flattens nested structs into independent slots. Fields are compared
        // by extent to count partial overlaps.
        HasOverlappingFields =
            fields.Any(f => f.Nested is { HasOverlappingFields: true })
            || fields
                .SelectMany(f => Enumerable.Range(f.Offset, f.Nested?.Size ?? 1))
                .GroupBy(cell => cell)
                .Any(g => g.Count() > 1);
    }

    public IReadOnlyList<StructField> Fields { get; }

    public bool IsValueType => true;

    /// <summary>Gets the instance size in cells.</summary>
    public int Size { get; }

    /// <summary>Gets a value indicating whether any two fields share a cell.</summary>
    public bool HasOverlappingFields { get; }

    public static StructShape FromFields(IReadOnlyList<StructField> fields)
    {
        return new StructShape(fields, fields.Count);
    }

    /// <summary>
    ///     Builds <paramref name="type" />'s <see cref="StructShape" /> from its declared instance fields.
    /// </summary>
    public static StructShape FromTypeDefinition(
        TypeDefinition type,
        GenericContext context = default,
        Func<TypeDefinition, StructShape>? nested = null,
        Func<Instantiation, StructShape>? nestedGeneric = null)
    {
        List<FieldDefinition> instanceFields = [.. type.Fields.Where(f => !f.IsStatic)];

        // Nested shapes are resolved first because later offsets depend on their size.
        var nestedShapes = new StructShape?[instanceFields.Count];
        var fieldWidths = new (string Name, int Width)[instanceFields.Count];
        var resolvedTypes = new TypeSignature[instanceFields.Count];
        for (var i = 0; i < instanceFields.Count; i++)
        {
            var field = instanceFields[i];
            var fieldType = field.Signature!.FieldType.InstantiateGenericTypes(context);
            resolvedTypes[i] = fieldType;

            // Primitives, pointers and unsubstituted parameters fall through to the scalar default.
            StructShape? nestedShape;
            if (fieldType is TypeDefOrRefSignature tdr)
            {
                // An enum is one scalar cell. As a nested shape its leaf would be 'Tag.value__' and a stfld would
                // resolve to nothing.
                if (tdr.Type is TypeDefinition { IsEnum: true })
                {
                    nestedShape = null;
                }
                else if (tdr.Type is TypeDefinition plainNestedType && plainNestedType.IsValueType)
                {
                    nestedShape = nested?.Invoke(plainNestedType);
                    if (nestedShape is null)
                        throw new UnsupportedIlException(null,
                            $"Field '{field.Name}' of type '{type.FullName}' is itself value type "
                            + $"'{plainNestedType.FullName}' whose shape could not be resolved. Falling back to "
                            + $"avoid mis-sizing.");
                }
                else if (HostValueLocals.IsHostSlotType(fieldType))
                {
                    // A host owned framework value type is one cell with an object table handle just as in a local.
                    nestedShape = null;
                }
                else if (tdr.IsValueType)
                {
                    // A value type with no shape that the host does not own has an unknown size.
                    throw new UnsupportedIlException(null,
                        $"Field '{field.Name}' of type '{type.FullName}' has unrecognized value-type "
                        + $"'{fieldType}'. Falling back to avoid mis-sizing.");
                }
                else
                {
                    nestedShape = null;
                }
            }
            else if (fieldType is GenericInstanceTypeSignature gi)
            {
                if (gi.GenericType is TypeDefinition genNestedType && genNestedType.IsValueType)
                {
                    nestedShape = nestedGeneric?.Invoke(new Instantiation(genNestedType, [.. gi.TypeArguments]));
                    if (nestedShape is null)
                        throw new UnsupportedIlException(null,
                            $"Field '{field.Name}' of type '{type.FullName}' is itself the generic value-type "
                            + $"instantiation '{fieldType}' whose shape could not be resolved. Falling back to "
                            + $"avoid mis-sizing.");
                }
                else if (NullableShape.WrappedTypeOf(gi) is { } wrappedField)
                {
                    // This compiler lays out Nullable itself.
                    nestedShape = NullableShape.Of(wrappedField);
                }
                else if (HostValueLocals.IsHostSlotType(fieldType))
                {
                    nestedShape = null;
                }
                else if (gi.IsValueType)
                {
                    throw new UnsupportedIlException(null,
                        $"Field '{field.Name}' of type '{type.FullName}' has unrecognized generic value-type "
                        + $"instantiation '{fieldType}'. Falling back to avoid mis-sizing.");
                }
                else
                {
                    nestedShape = null;
                }
            }
            else
            {
                nestedShape = null;
            }

            nestedShapes[i] = nestedShape;
            fieldWidths[i] = (field.Name!.ToString(), nestedShape?.Size ?? 1);
        }

        // Explicit layout takes offsets from the [FieldOffset] rows and is the only way to express a union.
        var layout = type.IsExplicitLayout
            ? ExplicitLayout(type, instanceFields, fieldWidths, resolvedTypes)
            : new ObjectLayout(fieldWidths);

        var fields = new StructField[instanceFields.Count];
        for (var i = 0; i < instanceFields.Count; i++)
        {
            var field = instanceFields[i];
            fields[i] = new StructField(
                field.Name!.ToString(),
                layout.FieldOffset(field.Name!.ToString()),
                WidthInference.WidthOf(resolvedTypes[i]),
                nestedShapes[i]);
        }

        return new StructShape(fields, layout.Size);
    }

    private static ObjectLayout ExplicitLayout(
        TypeDefinition type,
        IReadOnlyList<FieldDefinition> instanceFields,
        IReadOnlyList<(string Name, int Width)> fieldWidths,
        IReadOnlyList<TypeSignature> resolvedTypes)
    {
        var placed = new (string Name, int ByteOffset, int Width)[instanceFields.Count];
        for (var i = 0; i < instanceFields.Count; i++)
        {
            var field = instanceFields[i];
            if (field.FieldOffset is not { } byteOffset)
                throw new UnsupportedIlException(null,
                    $"Field '{field.Name}' of explicit-layout type '{type.FullName}' declares no "
                    + $"[FieldOffset]. Refusing to invent one.");
            placed[i] = (fieldWidths[i].Name, byteOffset, fieldWidths[i].Width);
        }

        // ClassSize is a uint. An unchecked cast of a hostile value would wrap the rounding arithmetic.
        int? declaredSizeBytes = null;
        if (type.ClassLayout is { } classLayout && classLayout.ClassSize != 0)
        {
            if (classLayout.ClassSize > int.MaxValue - (ObjectLayout.CellBytes - 1))
                throw new UnsupportedIlException(null,
                    $"Explicit-layout type '{type.FullName}' declares a size of {classLayout.ClassSize} bytes. That is "
                    + "beyond the range this compiler can express as a cell count.");
            declaredSizeBytes = (int)classLayout.ClassSize;
        }

        var layout = new ObjectLayout(placed, declaredSizeBytes);

        // Several occupants of a cell make a union. Only the eight byte scalar kind is honored.
        var occupants = new Dictionary<int, List<int>>();
        for (var i = 0; i < instanceFields.Count; i++)
        {
            var baseCell = layout.FieldOffset(placed[i].Name);
            for (var c = 0; c < placed[i].Width; c++)
                (occupants.TryGetValue(baseCell + c, out var at) ? at : occupants[baseCell + c] = []).Add(i);
        }

        foreach (var (cell, sharers) in occupants)
        {
            if (sharers.Count < 2) continue;
            foreach (var i in sharers)
            {
                if (placed[i].Width != 1)
                    throw new UnsupportedIlException(null,
                        $"Field '{placed[i].Name}' of explicit-layout type '{type.FullName}' spans "
                        + $"{placed[i].Width} cells and overlaps another field at cell {cell}. A partially-aliased "
                        + $"nested value type is not representable.");
                if (!IsCellWideScalar(resolvedTypes[i]))
                    throw new UnsupportedIlException(null,
                        $"Field '{placed[i].Name}' of explicit-layout type '{type.FullName}' shares cell {cell} but "
                        + $"its type '{resolvedTypes[i]}' is not an eight-byte scalar. This machine's cell can only "
                        + "reinterpret a long/double pair.");
            }
        }

        return layout;
    }

    private static bool IsCellWideScalar(TypeSignature type)
    {
        return type.ElementType is ElementType.I8 or ElementType.U8 or ElementType.R8;
    }

    /// <summary>Builds <paramref name="type" />'s shape with its nested shapes using a new cache.</summary>
    public static StructShape FromTypeDefinitionRecursive(TypeDefinition type)
    {
        var cache = new Dictionary<TypeDefinition, StructShape>();
        var resolving = new HashSet<TypeDefinition>();

        StructShape Resolve(TypeDefinition t)
        {
            if (cache.TryGetValue(t, out var cached)) return cached;
            if (!resolving.Add(t))
                throw new UnsupportedIlException(null,
                    $"A cyclic struct-field graph (type '{t.FullName}' re-entered while its own nested fields were "
                    + $"still resolving) is not supported.");
            var shape = FromTypeDefinition(t, nested: Resolve);
            resolving.Remove(t);
            cache[t] = shape;
            return shape;
        }

        return Resolve(type);
    }
}
