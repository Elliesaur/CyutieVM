namespace CyutieVM.Core.Front.Collections;

/// <summary>Adapts a host list to an owned read only list.</summary>
internal sealed class CustomInterfaceReadOnlyList<T> : ICustomReadOnlyList<T>
{
    private readonly IReadOnlyList<T> _source;

    private CustomInterfaceReadOnlyList(IReadOnlyList<T> source)
    {
        _source = source;
    }

    public int Count => _source.Count;

    internal static ICustomReadOnlyList<T>? Cast(object? value)
    {
        if (value is null) return null;
        if (value is ICustomReadOnlyList<T> owned) return owned;

        return new CustomInterfaceReadOnlyList<T>((IReadOnlyList<T>)value);
    }

    public void ItemInto(int index, ref T into)
    {
        into = _source[index];
    }

    ICustomEnumerator<T> ICustomEnumerable<T>.GetEnumerator()
    {
        return new CustomInterfaceWalker<T>(_source.GetEnumerator());
    }
}
