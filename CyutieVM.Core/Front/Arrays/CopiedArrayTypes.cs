using AsmResolver.DotNet;

namespace CyutieVM.Core.Front.Arrays;

/// <summary>Holds the element types of the arrays framework calls return that are copied into the engine.</summary>
internal sealed class CopiedArrayTypes
{
    private readonly HashSet<string> _elements;

    public CopiedArrayTypes(IEnumerable<string> elements)
    {
        _elements = new HashSet<string>(elements, StringComparer.Ordinal);
    }

    public static CopiedArrayTypes None { get; } = new([]);

    /// <summary>
    ///     Returns the element type of a returned array that is copied into the engine. It is <c>null</c> when the
    ///     array is not copied in.
    /// </summary>
    public string? CopiedElementType(IMethodDescriptor method)
    {
        return ArrayMarshalSynthesis.ReturnedElementType(method) is { } element && _elements.Contains(element)
            ? element
            : null;
    }
}
