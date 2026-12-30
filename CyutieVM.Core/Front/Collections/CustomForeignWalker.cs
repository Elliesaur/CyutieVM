using System.Collections;

namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Passes an engine enumerator as a non-generic <c>IEnumerator</c> with boxed elements. A generic interface over a
///     program struct would refer to an engine type.
/// </summary>
internal sealed class CustomForeignWalker<T> : IEnumerator, IDisposable
{
    private readonly ICustomEnumerator<T> _walker;

    private CustomForeignWalker(ICustomEnumerator<T> walker)
    {
        _walker = walker;
    }

    public object? Current => _walker.Current;

    public static IEnumerator? Of(ICustomEnumerator<T>? walker)
    {
        return walker is null ? null : new CustomForeignWalker<T>(walker);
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
