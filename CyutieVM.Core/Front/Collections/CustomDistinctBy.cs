namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Replaces the framework's elements of a sequence over a struct the program declares that are distinct by a key
///     of a type the framework knows.
/// </summary>
internal sealed class CustomDistinctBy<T, TKey> : ICustomEnumerable<T>
{
    private readonly ICustomEnumerable<T> _source;
    private readonly Func<T, TKey> _keySelector;

    internal CustomDistinctBy(ICustomEnumerable<T> source, Func<T, TKey> keySelector)
    {
        _source = source;
        _keySelector = keySelector;
    }

    ICustomEnumerator<T> ICustomEnumerable<T>.GetEnumerator()
    {
        return new CustomDistinctByWalker<T, TKey>(_source.GetEnumerator(), _keySelector);
    }
}
