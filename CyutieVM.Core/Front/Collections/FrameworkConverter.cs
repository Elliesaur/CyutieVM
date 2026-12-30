namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Converts a <see cref="CustomList{T}" /> into a framework list of a type that is not a program struct.
/// </summary>
internal static class FrameworkConverter<TInput, TOutput>
{
    public static List<TOutput> Convert(CustomList<TInput> source, Converter<TInput, TOutput> converter)
    {
        if (converter is null)
            throw new ArgumentNullException("converter");

        var list = new List<TOutput>(source.Count);
        for (var at = 0; at < source.Count; at++) list.Add(converter(source[at]));

        return list;
    }
}
