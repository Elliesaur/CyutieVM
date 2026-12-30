using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Front.Structs;

/// <summary>Describes <c>System.Nullable&lt;T&gt;</c> as a two cell value type.</summary>
internal static class NullableShape
{
    public const string OpenTypeName = "System.Nullable`1";

    public const string HasValueField = "hasValue";

    public const string ValueField = "value";

    /// <summary>Gets the type a nullable wraps or null if this compiler cannot shape it.</summary>
    public static TypeSignature? WrappedTypeOf(TypeSignature? type)
    {
        if (type is not GenericInstanceTypeSignature { TypeArguments.Count: 1 } instance) return null;
        if (instance.GenericType?.IsTypeOf("System", "Nullable`1") != true) return null;

        // A module that owns its nullables has the framework's only as a one cell box.
        if (FrameworkNullables.IsBoxed(instance)) return null;

        var wrapped = instance.TypeArguments[0];

        // Only scalars and enums are shaped. A value type with its own shape would be sized at one cell.
        if (StructFieldAccess.StructTypeOf(wrapped) is not null) return null;
        if (StructFieldAccess.GenericStructInstantiationOf(wrapped) is not null) return null;
        if (wrapped is GenericInstanceTypeSignature) return null;

        return WidthInference.WidthOf(wrapped) is Width.Int32 or Width.Int64 ? wrapped : null;
    }

    public static StructShape Of(TypeSignature wrapped)
    {
        return StructShape.FromFields(
        [
            new StructField(HasValueField, 0, Width.Int32, null),
            new StructField(ValueField, 1, WidthInference.WidthOf(wrapped), null)
        ]);
    }
}
