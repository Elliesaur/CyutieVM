namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces OfType and Cast between program classes over an engine sequence.</summary>
internal static class CustomCasts<TSource, TResult>
    where TSource : class
{
    public static ICustomEnumerable<TResult> OfType(ICustomEnumerable<TSource> source)
    {
        if (source is null) throw new ArgumentNullException("source");

        return new CustomCast<TSource, TResult>(source, true);
    }

    public static ICustomEnumerable<TResult> Cast(ICustomEnumerable<TSource> source)
    {
        if (source is null) throw new ArgumentNullException("source");

        return new CustomCast<TSource, TResult>(source, false);
    }
}
