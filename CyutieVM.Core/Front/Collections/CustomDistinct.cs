namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's distinct elements of a sequence over a struct the program declares.</summary>
internal sealed class CustomDistinct<T> : ICustomEnumerable<T>
{
    private readonly ICustomEnumerable<T> _source;

    internal CustomDistinct(ICustomEnumerable<T> source)
    {
        _source = source;
    }

    ICustomEnumerator<T> ICustomEnumerable<T>.GetEnumerator()
    {
        return new CustomDistinctWalker<T>(_source.GetEnumerator());
    }
}
