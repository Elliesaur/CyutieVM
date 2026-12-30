using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Front.Metadata;

/// <summary>The corlib scalars that fit in one cell.</summary>
internal static class CorLibScalars
{
    private static readonly CorLibTypeFactory Anonymous =
        new(new AssemblyReference("mscorlib", new Version(4, 0, 0, 0)));

    private static readonly IReadOnlyDictionary<ElementType, CorLibScalar> Rows = new[]
    {
        Row(ElementType.Boolean, 8, false, false, false, false),
        Row(ElementType.Char, 16, false, false, false, false),
        Row(ElementType.I1, 8, true, false, false, true),
        Row(ElementType.U1, 8, false, false, false, true),
        Row(ElementType.I2, 16, true, false, false, true),
        Row(ElementType.U2, 16, false, false, false, true),
        Row(ElementType.I4, 32, true, false, false, true),
        Row(ElementType.U4, 32, false, false, false, true),
        Row(ElementType.I8, 64, true, false, false, true),
        Row(ElementType.U8, 64, false, false, false, true),
        Row(ElementType.R4, 32, true, true, false, true),
        Row(ElementType.R8, 64, true, true, false, true),
        Row(ElementType.I, 64, true, false, true, true),
        Row(ElementType.U, 64, false, false, true, true)
    }.ToDictionary(row => row.ElementType);

    public static ElementType? ElementTypeOf(ITypeDescriptor? type)
    {
        if (type is null) return null;

        var factory = (type as IModuleProvider)?.ContextModule?.CorLibTypeFactory ?? Anonymous;

        return factory.FromType(type)?.ElementType;
    }

    public static CorLibScalar? Of(ITypeDescriptor? type)
    {
        return ElementTypeOf(type) is { } elementType ? Of(elementType) : null;
    }

    public static CorLibScalar? Of(ElementType elementType)
    {
        return Rows.GetValueOrDefault(elementType);
    }

    private static CorLibScalar Row(ElementType elementType, int bits, bool isSigned, bool isFloat, bool isNative,
        bool isNumber)
    {
        return new CorLibScalar
        {
            ElementType = elementType,
            FullName = Anonymous.FromElementType(elementType)!.FullName,
            Bits = bits,
            IsSigned = isSigned,
            IsFloat = isFloat,
            IsNative = isNative,
            IsNumber = isNumber
        };
    }
}
