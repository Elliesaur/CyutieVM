namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces SelectMany where the inner sequences contain a program struct.</summary>
internal sealed class CustomSelectMany<T, TResult> : ICustomEnumerable<TResult>
{
    private readonly ICustomEnumerable<T> _source;
    private readonly Func<T, ICustomEnumerable<TResult>> _selector;

    internal CustomSelectMany(ICustomEnumerable<T> source, Func<T, ICustomEnumerable<TResult>> selector)
    {
        _source = source;
        _selector = selector;
    }

    ICustomEnumerator<TResult> ICustomEnumerable<TResult>.GetEnumerator()
    {
        return new CustomSelectManyWalker<T, TResult>(_source.GetEnumerator(), _selector);
    }
}
