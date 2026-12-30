namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's sequence of one repeated element where the engine owns the element.</summary>
internal sealed class CustomRepeat<T> : ICustomEnumerable<T>
{
    private readonly T _element;
    private readonly int _count;

    internal CustomRepeat(T element, int count)
    {
        _element = element;
        _count = count;
    }

    ICustomEnumerator<T> ICustomEnumerable<T>.GetEnumerator()
    {
        return new CustomRepeatWalker<T>(_element, _count);
    }
}
