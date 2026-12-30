namespace CyutieVM.Core.Front.Collections;

/// <summary>Converts a <see cref="CustomList{T}" /> into a list of another program struct.</summary>
internal static class CustomConverter<TInput, TOutput>
{
    public static CustomList<TOutput> Convert(CustomList<TInput> source, Converter<TInput, TOutput> converter)
    {
        if (converter is null)
            throw new ArgumentNullException("converter");

        var list = new CustomList<TOutput>(source.Count);
        for (var at = 0; at < source.Count; at++) list.Add(converter(source[at]));

        return list;
    }
}
