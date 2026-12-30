namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Replaces Sum, Average, Max and Min over nullable values and returns an owned nullable. The framework's cannot
///     read the owned sequence.
/// </summary>
// Nulls are skipped. An empty sum is zero while an empty average, maximum or minimum is null.
internal static class NullableRoutines
{
    public static int? Sum(IEnumerable<int?> source) => Sum(source, static value => value);

    public static int? Sum<TSource>(IEnumerable<TSource> source, Func<TSource, int?> selector)
    {
        Check(source, selector);

        var sum = 0;
        foreach (var item in source)
            if (selector(item) is { } value)
                sum = checked(sum + value);

        return sum;
    }

    public static long? Sum(IEnumerable<long?> source) => Sum(source, static value => value);

    public static long? Sum<TSource>(IEnumerable<TSource> source, Func<TSource, long?> selector)
    {
        Check(source, selector);

        var sum = 0L;
        foreach (var item in source)
            if (selector(item) is { } value)
                sum = checked(sum + value);

        return sum;
    }

    public static float? Sum(IEnumerable<float?> source) => Sum(source, static value => value);

    public static float? Sum<TSource>(IEnumerable<TSource> source, Func<TSource, float?> selector)
    {
        Check(source, selector);

        var sum = 0.0;
        foreach (var item in source)
            if (selector(item) is { } value)
                sum = sum + value;

        return (float)sum;
    }

    public static double? Sum(IEnumerable<double?> source) => Sum(source, static value => value);

    public static double? Sum<TSource>(IEnumerable<TSource> source, Func<TSource, double?> selector)
    {
        Check(source, selector);

        var sum = 0.0;
        foreach (var item in source)
            if (selector(item) is { } value)
                sum = sum + value;

        return sum;
    }

    public static decimal? Sum(IEnumerable<decimal?> source) => Sum(source, static value => value);

    public static decimal? Sum<TSource>(IEnumerable<TSource> source, Func<TSource, decimal?> selector)
    {
        Check(source, selector);

        var sum = 0m;
        foreach (var item in source)
            if (selector(item) is { } value)
                sum = sum + value;

        return sum;
    }

    public static double? Average(IEnumerable<int?> source) => Average(source, static value => value);

    public static double? Average<TSource>(IEnumerable<TSource> source, Func<TSource, int?> selector)
    {
        Check(source, selector);

        long sum = 0;
        long count = 0;
        foreach (var item in source)
            if (selector(item) is { } value)
            {
                sum = checked(sum + value);
                count++;
            }

        return count == 0 ? null : (double)sum / count;
    }

    public static double? Average(IEnumerable<long?> source) => Average(source, static value => value);

    public static double? Average<TSource>(IEnumerable<TSource> source, Func<TSource, long?> selector)
    {
        Check(source, selector);

        long sum = 0;
        long count = 0;
        foreach (var item in source)
            if (selector(item) is { } value)
            {
                sum = checked(sum + value);
                count++;
            }

        return count == 0 ? null : (double)sum / count;
    }

    public static float? Average(IEnumerable<float?> source) => Average(source, static value => value);

    public static float? Average<TSource>(IEnumerable<TSource> source, Func<TSource, float?> selector)
    {
        Check(source, selector);

        var sum = 0.0;
        long count = 0;
        foreach (var item in source)
            if (selector(item) is { } value)
            {
                sum = sum + value;
                count++;
            }

        return count == 0 ? null : (float)(sum / count);
    }

    public static double? Average(IEnumerable<double?> source) => Average(source, static value => value);

    public static double? Average<TSource>(IEnumerable<TSource> source, Func<TSource, double?> selector)
    {
        Check(source, selector);

        var sum = 0.0;
        long count = 0;
        foreach (var item in source)
            if (selector(item) is { } value)
            {
                sum = sum + value;
                count++;
            }

        return count == 0 ? null : sum / count;
    }

    public static decimal? Average(IEnumerable<decimal?> source) => Average(source, static value => value);

    public static decimal? Average<TSource>(IEnumerable<TSource> source, Func<TSource, decimal?> selector)
    {
        Check(source, selector);

        var sum = 0m;
        long count = 0;
        foreach (var item in source)
            if (selector(item) is { } value)
            {
                sum = sum + value;
                count++;
            }

        return count == 0 ? null : sum / count;
    }

    // NaN is ordered below every number. Max passes over it and Min keeps it.
    public static int? Max(IEnumerable<int?> source) => Max(source, static value => value);

    public static int? Max<TSource>(IEnumerable<TSource> source, Func<TSource, int?> selector) =>
        Extreme(source, selector, static (value, found) => value > found);

    public static long? Max(IEnumerable<long?> source) => Max(source, static value => value);

    public static long? Max<TSource>(IEnumerable<TSource> source, Func<TSource, long?> selector) =>
        Extreme(source, selector, static (value, found) => value > found);

    public static float? Max(IEnumerable<float?> source) => Max(source, static value => value);

    public static float? Max<TSource>(IEnumerable<TSource> source, Func<TSource, float?> selector) =>
        Extreme(source, selector, static (value, found) => value > found || float.IsNaN(found));

    public static double? Max(IEnumerable<double?> source) => Max(source, static value => value);

    public static double? Max<TSource>(IEnumerable<TSource> source, Func<TSource, double?> selector) =>
        Extreme(source, selector, static (value, found) => value > found || double.IsNaN(found));

    public static decimal? Max(IEnumerable<decimal?> source) => Max(source, static value => value);

    public static decimal? Max<TSource>(IEnumerable<TSource> source, Func<TSource, decimal?> selector) =>
        Extreme(source, selector, static (value, found) => value > found);

    public static int? Min(IEnumerable<int?> source) => Min(source, static value => value);

    public static int? Min<TSource>(IEnumerable<TSource> source, Func<TSource, int?> selector) =>
        Extreme(source, selector, static (value, found) => value < found);

    public static long? Min(IEnumerable<long?> source) => Min(source, static value => value);

    public static long? Min<TSource>(IEnumerable<TSource> source, Func<TSource, long?> selector) =>
        Extreme(source, selector, static (value, found) => value < found);

    public static float? Min(IEnumerable<float?> source) => Min(source, static value => value);

    public static float? Min<TSource>(IEnumerable<TSource> source, Func<TSource, float?> selector) =>
        Extreme(source, selector, static (value, found) => value < found || float.IsNaN(value));

    public static double? Min(IEnumerable<double?> source) => Min(source, static value => value);

    public static double? Min<TSource>(IEnumerable<TSource> source, Func<TSource, double?> selector) =>
        Extreme(source, selector, static (value, found) => value < found || double.IsNaN(value));

    public static decimal? Min(IEnumerable<decimal?> source) => Min(source, static value => value);

    public static decimal? Min<TSource>(IEnumerable<TSource> source, Func<TSource, decimal?> selector) =>
        Extreme(source, selector, static (value, found) => value < found);

    private static T? Extreme<TSource, T>(
        IEnumerable<TSource> source, Func<TSource, T?> selector, Func<T, T, bool> replaces)
        where T : struct
    {
        Check(source, selector);

        T? found = null;
        foreach (var item in source)
            if (selector(item) is { } value && (found is not { } held || replaces(value, held)))
                found = value;

        return found;
    }

    private static void Check<TSource, T>(IEnumerable<TSource> source, Func<TSource, T> selector)
    {
        if (source is null) throw new ArgumentNullException(nameof(source));
        if (selector is null) throw new ArgumentNullException(nameof(selector));
    }
}
