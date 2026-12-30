namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's reversed sequence over a struct the program declares.</summary>
internal sealed class CustomReverse<T> : ICustomEnumerable<T>
{
    private readonly ICustomEnumerable<T> _source;

    internal CustomReverse(ICustomEnumerable<T> source)
    {
        _source = source;
    }

    ICustomEnumerator<T> ICustomEnumerable<T>.GetEnumerator()
    {
        return new CustomReverseWalker<T>(_source);
    }
}
