using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Compile.Layout;

/// <summary>Determines which cells of an instance a collection must read for references.</summary>
internal static class ReferenceCells
{
    public static IReadOnlyList<int> Of(TypeDefinition type, IReadOnlyList<string> baseCells, ObjectLayout layout)
    {
        HashSet<int> cells = [];
        foreach (var name in baseCells) cells.Add(layout.FieldOffset(name));

        foreach (var (key, field, width) in TypeShapeBuilder.InstanceFields(type))
        {
            if (!MayRefer(field.Signature?.FieldType)) continue;

            var first = layout.FieldOffset(key);
            for (var cell = first; cell < first + width; cell++) cells.Add(cell);
        }

        return [.. cells.Order()];
    }

    public static bool MayRefer(TypeSignature? type)
    {
        if (type is null) return true;

        switch (type.ElementType)
        {
            case var scalar when CorLibScalars.Of(scalar) is not null:
                return false;
            case ElementType.ValueType:
                return type is not TypeDefOrRefSignature valued || MayRefer(valued.Type);
            default:
                return true;
        }
    }

    public static bool MayRefer(ITypeDefOrRef? type)
    {
        if (type is null) return true;
        if (type is TypeSpecification { Signature: { } specified }) return MayRefer(specified);
        if (CorLibScalars.Of(type) is not null) return false;

        type.Resolve((type as IModuleProvider)?.ContextModule?.RuntimeContext, out TypeDefinition? definition);

        return definition is not { IsEnum: true };
    }

    public static bool IsReference(ITypeDefOrRef? type)
    {
        if (type is null) return false;
        if (type is TypeSpecification { Signature: { } specified }) return !specified.IsValueType;

        type.Resolve((type as IModuleProvider)?.ContextModule?.RuntimeContext, out TypeDefinition? definition);

        return definition is { IsValueType: false };
    }
}
