namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces TakeWhile and SkipWhile.</summary>
internal sealed class CustomWhile<T> : ICustomEnumerable<T>
{
    private readonly ICustomEnumerable<T> _source;
    private readonly Func<T, bool> _predicate;
    private readonly bool _takes;

    internal CustomWhile(ICustomEnumerable<T> source, Func<T, bool> predicate, bool takes)
    {
        _source = source;
        _predicate = predicate;
        _takes = takes;
    }

    ICustomEnumerator<T> ICustomEnumerable<T>.GetEnumerator()
    {
        return new CustomWhileWalker<T>(_source.GetEnumerator(), _predicate, _takes);
    }
}
