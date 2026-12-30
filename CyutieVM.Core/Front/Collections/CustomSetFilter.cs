namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces Except and Intersect over two engine sequences.</summary>
internal sealed class CustomSetFilter<T> : ICustomEnumerable<T>
{
    private readonly ICustomEnumerable<T> _first;
    private readonly ICustomEnumerable<T> _second;
    private readonly bool _common;

    internal CustomSetFilter(ICustomEnumerable<T> first, ICustomEnumerable<T> second, bool common)
    {
        _first = first;
        _second = second;
        _common = common;
    }

    ICustomEnumerator<T> ICustomEnumerable<T>.GetEnumerator()
    {
        return new CustomSetFilterWalker<T>(_first.GetEnumerator(), _second, _common);
    }
}
