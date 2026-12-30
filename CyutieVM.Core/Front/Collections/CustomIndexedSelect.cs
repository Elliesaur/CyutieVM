namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's projection whose selector also takes each element's index in the walk.</summary>
internal sealed class CustomIndexedSelect<T, TResult> : ICustomEnumerable<TResult>
{
    private readonly ICustomEnumerable<T> _source;
    private readonly Func<T, int, TResult> _selector;

    internal CustomIndexedSelect(ICustomEnumerable<T> source, Func<T, int, TResult> selector)
    {
        _source = source;
        _selector = selector;
    }

    ICustomEnumerator<TResult> ICustomEnumerable<TResult>.GetEnumerator()
    {
        return new CustomIndexedSelectWalker<T, TResult>(_source.GetEnumerator(), _selector);
    }
}
