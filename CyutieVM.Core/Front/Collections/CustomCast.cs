namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's OfType and Cast sequences.</summary>
internal sealed class CustomCast<TSource, TResult> : ICustomEnumerable<TResult>
    where TSource : class
{
    private readonly ICustomEnumerable<TSource> _source;
    private readonly bool _filters;

    internal CustomCast(ICustomEnumerable<TSource> source, bool filters)
    {
        _source = source;
        _filters = filters;
    }

    ICustomEnumerator<TResult> ICustomEnumerable<TResult>.GetEnumerator()
    {
        return new CustomCastWalker<TSource, TResult>(_source.GetEnumerator(), _filters);
    }
}
