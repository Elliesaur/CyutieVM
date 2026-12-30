namespace CyutieVM.Core.Front.Collections;

/// <summary>Passes a derived class sequence as a base class sequence. The owned interface is not covariant.</summary>
internal sealed class CustomCovariantSequence<TFrom, TTo> : ICustomEnumerable<TTo>
    where TFrom : class, TTo
    where TTo : class
{
    private readonly ICustomEnumerable<TFrom> _source;

    private CustomCovariantSequence(ICustomEnumerable<TFrom> source)
    {
        _source = source;
    }

    internal static CustomCovariantSequence<TFrom, TTo>? Of(ICustomEnumerable<TFrom>? source)
    {
        return source is null ? null : new CustomCovariantSequence<TFrom, TTo>(source);
    }

    ICustomEnumerator<TTo> ICustomEnumerable<TTo>.GetEnumerator()
    {
        return new CustomCovariantWalker<TFrom, TTo>(_source.GetEnumerator());
    }
}
