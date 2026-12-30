namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the indexed SelectMany over an engine sequence.</summary>
internal sealed class CustomIndexedSelectMany<T, TResult> : ICustomEnumerable<TResult>
{
    private readonly ICustomEnumerable<T> _source;
    private readonly Func<T, int, ICustomEnumerable<TResult>> _selector;

    internal CustomIndexedSelectMany(ICustomEnumerable<T> source, Func<T, int, ICustomEnumerable<TResult>> selector)
    {
        _source = source;
        _selector = selector;
    }

    ICustomEnumerator<TResult> ICustomEnumerable<TResult>.GetEnumerator()
    {
        return new CustomIndexedSelectManyWalker<T, TResult>(_source.GetEnumerator(), _selector);
    }
}
