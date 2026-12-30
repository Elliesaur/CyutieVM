namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's filtered sequence over a struct the program declares.</summary>
internal sealed class CustomWhere<T> : ICustomEnumerable<T>
{
    private readonly ICustomEnumerable<T> _source;
    private readonly Func<T, bool> _predicate;

    internal CustomWhere(ICustomEnumerable<T> source, Func<T, bool> predicate)
    {
        _source = source;
        _predicate = predicate;
    }

    ICustomEnumerator<T> ICustomEnumerable<T>.GetEnumerator()
    {
        return new CustomWhereWalker<T>(_source.GetEnumerator(), _predicate);
    }
}
