namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's concatenation of two sequences the engine owns.</summary>
internal sealed class CustomConcat<T> : ICustomEnumerable<T>
{
    private readonly ICustomEnumerable<T> _first;
    private readonly ICustomEnumerable<T> _second;

    internal CustomConcat(ICustomEnumerable<T> first, ICustomEnumerable<T> second)
    {
        _first = first;
        _second = second;
    }

    ICustomEnumerator<T> ICustomEnumerable<T>.GetEnumerator()
    {
        return new CustomConcatWalker<T>(_first.GetEnumerator(), _second);
    }
}
