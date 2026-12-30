using System.Collections;

namespace CyutieVM.Core.Front.Collections;

/// <summary>Passes an engine enumerator to the framework as an <c>IEnumerator&lt;T&gt;</c>.</summary>
internal sealed class CustomForeignEnumerator<T> : IEnumerator<T>
{
    private readonly ICustomEnumerator<T> _walker;

    private CustomForeignEnumerator(ICustomEnumerator<T> walker)
    {
        _walker = walker;
    }

    public T Current => _walker.Current;

    object? IEnumerator.Current => _walker.Current;

    public static IEnumerator<T>? Of(ICustomEnumerator<T>? walker)
    {
        return walker is null ? null : new CustomForeignEnumerator<T>(walker);
    }

    public bool MoveNext()
    {
        return _walker.MoveNext();
    }

    public void Reset()
    {
        throw new NotSupportedException();
    }

    public void Dispose()
    {
        _walker.Dispose();
    }
}
