using AsmResolver.DotNet;
using AsmResolver.DotNet.Memory;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Front.Metadata;

/// <summary>Returns the size the host gives a value of a type from metadata alone.</summary>
internal static class HostLayout
{
    private const bool Is32Bit = false;

    /// <summary>Gets the size in bytes of a value of a named type or null if the metadata does not fix it.</summary>
    public static int? SizeOf(ITypeDefOrRef named)
    {
        if ((named as IModuleProvider)?.ContextModule?.RuntimeContext is not { } context) return null;

        TypeMemoryLayout layout;
        try
        {
            layout = named.GetImpliedMemoryLayout(context, Is32Bit);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException
                                              or NotSupportedException)
        {
            return null;
        }

        if (named is TypeSpecification { Signature: not GenericInstanceTypeSignature }) return (int)layout.Size;

        named.Resolve(context, out var definition);
        if (definition is null) return null;
        if (!definition.IsValueType) return (int)layout.Size;

        return IsFixed(layout, context) ? (int)layout.Size : null;
    }

    private static bool IsFixed(TypeMemoryLayout layout, RuntimeContext context)
    {
        if (layout.IsReferenceOrContainsReferences) return false;
        if (CorLibScalars.Of(layout.Type) is not null) return true;

        var named = layout.Type as ITypeDefOrRef ?? (layout.Type as TypeSignature)?.GetUnderlyingTypeDefOrRef();
        if (named is null) return false;

        named.Resolve(context, out var definition);
        if (definition is null) return false;
        if (definition.IsEnum) return true;
        if (definition.IsAutoLayout) return false;

        return layout.GetFields().All(field => IsFixed(layout[field].ContentsLayout, context));
    }
}
