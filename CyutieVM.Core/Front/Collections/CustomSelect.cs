namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's projected sequence where both elements are structs the program declares.</summary>
internal sealed class CustomSelect<T, TResult> : ICustomEnumerable<TResult>
{
    private readonly ICustomEnumerable<T> _source;
    private readonly Func<T, TResult> _selector;

    internal CustomSelect(ICustomEnumerable<T> source, Func<T, TResult> selector)
    {
        _source = source;
        _selector = selector;
    }

    ICustomEnumerator<TResult> ICustomEnumerable<TResult>.GetEnumerator()
    {
        return new CustomSelectWalker<T, TResult>(_source.GetEnumerator(), _selector);
    }
}
