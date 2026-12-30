namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces Select and SelectMany from a framework typed sequence into a program struct.</summary>
internal static class CustomInwardProjection<T, TResult>
{
    public static ICustomEnumerable<TResult> Select(IEnumerable<T> source, Func<T, TResult> selector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        return new CustomSelect<T, TResult>(CustomInterfaceSequence<T>.Of(source)!, selector);
    }

    public static ICustomEnumerable<TResult> SelectMany(
        IEnumerable<T> source, Func<T, ICustomEnumerable<TResult>> selector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        return new CustomSelectMany<T, TResult>(CustomInterfaceSequence<T>.Of(source)!, selector);
    }
}
