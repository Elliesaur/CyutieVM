namespace CyutieVM.Core.Front.Collections;

/// <summary>Adapts a framework sequence of the host or a program class to an owned query.</summary>
internal sealed class CustomInterfaceSequence<T> : ICustomEnumerable<T>
{
    private readonly IEnumerable<T> _source;

    private CustomInterfaceSequence(IEnumerable<T> source)
    {
        _source = source;
    }

    internal static CustomInterfaceSequence<T>? Of(IEnumerable<T>? source)
    {
        return source is null ? null : new CustomInterfaceSequence<T>(source);
    }

    ICustomEnumerator<T> ICustomEnumerable<T>.GetEnumerator()
    {
        return new CustomInterfaceWalker<T>(_source.GetEnumerator());
    }
}
