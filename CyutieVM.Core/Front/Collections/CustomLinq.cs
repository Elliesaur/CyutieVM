using System.Text;

namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the query operators over owned sequences of program structs or arrays.</summary>
// Each operator has its own loop because a shared fold would add a delegate call per element inside the engine.
internal static class CustomLinq<T>
{
    private const string NoElements = "Sequence contains no elements";
    private const string NoMatch = "Sequence contains no matching element";
    private const string MoreThanOne = "Sequence contains more than one element";
    private const string MoreThanOneMatch = "Sequence contains more than one matching element";

    public static int Count(ICustomEnumerable<T> source)
    {
        if (source is null) throw new ArgumentNullException("source");

        var count = 0;
        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext()) count = checked(count + 1);
        }
        finally
        {
            walker.Dispose();
        }

        return count;
    }

    public static int Count(ICustomEnumerable<T> source, Func<T, bool> predicate)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (predicate is null) throw new ArgumentNullException("predicate");

        var count = 0;
        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext())
                if (predicate(walker.Current))
                    count = checked(count + 1);
        }
        finally
        {
            walker.Dispose();
        }

        return count;
    }

    public static bool Any(ICustomEnumerable<T> source)
    {
        if (source is null) throw new ArgumentNullException("source");

        var walker = source.GetEnumerator();
        try
        {
            return walker.MoveNext();
        }
        finally
        {
            walker.Dispose();
        }
    }

    public static bool Any(ICustomEnumerable<T> source, Func<T, bool> predicate)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (predicate is null) throw new ArgumentNullException("predicate");

        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext())
                if (predicate(walker.Current))
                    return true;
        }
        finally
        {
            walker.Dispose();
        }

        return false;
    }

    public static bool All(ICustomEnumerable<T> source, Func<T, bool> predicate)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (predicate is null) throw new ArgumentNullException("predicate");

        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext())
                if (!predicate(walker.Current))
                    return false;
        }
        finally
        {
            walker.Dispose();
        }

        return true;
    }

    public static bool Contains(ICustomEnumerable<T> source, T value)
    {
        if (source is null) throw new ArgumentNullException("source");

        var comparer = EqualityComparer<T>.Default;
        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext())
                if (comparer.Equals(walker.Current, value))
                    return true;
        }
        finally
        {
            walker.Dispose();
        }

        return false;
    }

    public static T First(ICustomEnumerable<T> source)
    {
        if (source is null) throw new ArgumentNullException("source");

        var walker = source.GetEnumerator();
        try
        {
            if (walker.MoveNext()) return walker.Current;
        }
        finally
        {
            walker.Dispose();
        }

        throw new InvalidOperationException(NoElements);
    }

    public static T First(ICustomEnumerable<T> source, Func<T, bool> predicate)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (predicate is null) throw new ArgumentNullException("predicate");

        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext())
            {
                var item = walker.Current;
                if (predicate(item)) return item;
            }
        }
        finally
        {
            walker.Dispose();
        }

        throw new InvalidOperationException(NoMatch);
    }

    public static T FirstOrDefault(ICustomEnumerable<T> source)
    {
        if (source is null) throw new ArgumentNullException("source");

        var walker = source.GetEnumerator();
        try
        {
            if (walker.MoveNext()) return walker.Current;
        }
        finally
        {
            walker.Dispose();
        }

        return default!;
    }

    public static T FirstOrDefault(ICustomEnumerable<T> source, Func<T, bool> predicate)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (predicate is null) throw new ArgumentNullException("predicate");

        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext())
            {
                var item = walker.Current;
                if (predicate(item)) return item;
            }
        }
        finally
        {
            walker.Dispose();
        }

        return default!;
    }

    public static int Sum(ICustomEnumerable<T> source, Func<T, int> selector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        var sum = 0;
        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext()) sum = checked(sum + selector(walker.Current));
        }
        finally
        {
            walker.Dispose();
        }

        return sum;
    }

    public static long Sum(ICustomEnumerable<T> source, Func<T, long> selector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        var sum = 0L;
        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext()) sum = checked(sum + selector(walker.Current));
        }
        finally
        {
            walker.Dispose();
        }

        return sum;
    }

    public static double Sum(ICustomEnumerable<T> source, Func<T, double> selector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        var sum = 0.0;
        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext()) sum += selector(walker.Current);
        }
        finally
        {
            walker.Dispose();
        }

        return sum;
    }

    public static decimal Sum(ICustomEnumerable<T> source, Func<T, decimal> selector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        var sum = 0m;
        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext()) sum += selector(walker.Current);
        }
        finally
        {
            walker.Dispose();
        }

        return sum;
    }

    public static int Max(ICustomEnumerable<T> source, Func<T, int> selector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        var walker = source.GetEnumerator();
        try
        {
            if (!walker.MoveNext()) throw new InvalidOperationException(NoElements);

            var value = selector(walker.Current);
            while (walker.MoveNext())
            {
                var next = selector(walker.Current);
                if (next > value) value = next;
            }

            return value;
        }
        finally
        {
            walker.Dispose();
        }
    }

    public static int Min(ICustomEnumerable<T> source, Func<T, int> selector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        var walker = source.GetEnumerator();
        try
        {
            if (!walker.MoveNext()) throw new InvalidOperationException(NoElements);

            var value = selector(walker.Current);
            while (walker.MoveNext())
            {
                var next = selector(walker.Current);
                if (next < value) value = next;
            }

            return value;
        }
        finally
        {
            walker.Dispose();
        }
    }

    public static long Max(ICustomEnumerable<T> source, Func<T, long> selector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        var walker = source.GetEnumerator();
        try
        {
            if (!walker.MoveNext()) throw new InvalidOperationException(NoElements);

            var value = selector(walker.Current);
            while (walker.MoveNext())
            {
                var next = selector(walker.Current);
                if (next > value) value = next;
            }

            return value;
        }
        finally
        {
            walker.Dispose();
        }
    }

    public static long Min(ICustomEnumerable<T> source, Func<T, long> selector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        var walker = source.GetEnumerator();
        try
        {
            if (!walker.MoveNext()) throw new InvalidOperationException(NoElements);

            var value = selector(walker.Current);
            while (walker.MoveNext())
            {
                var next = selector(walker.Current);
                if (next < value) value = next;
            }

            return value;
        }
        finally
        {
            walker.Dispose();
        }
    }

    // NaN sorts below every number and any later element replaces a held NaN.
    public static double Max(ICustomEnumerable<T> source, Func<T, double> selector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        var walker = source.GetEnumerator();
        try
        {
            if (!walker.MoveNext()) throw new InvalidOperationException(NoElements);

            var value = selector(walker.Current);
            while (walker.MoveNext())
            {
                var next = selector(walker.Current);
                if (next > value || double.IsNaN(value)) value = next;
            }

            return value;
        }
        finally
        {
            walker.Dispose();
        }
    }

    // NaN sorts below every number and the first NaN is the minimum.
    public static double Min(ICustomEnumerable<T> source, Func<T, double> selector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        var walker = source.GetEnumerator();
        try
        {
            if (!walker.MoveNext()) throw new InvalidOperationException(NoElements);

            var value = selector(walker.Current);
            if (double.IsNaN(value)) return value;

            while (walker.MoveNext())
            {
                var next = selector(walker.Current);
                if (next < value) value = next;
                else if (double.IsNaN(next)) return next;
            }

            return value;
        }
        finally
        {
            walker.Dispose();
        }
    }

    public static decimal Max(ICustomEnumerable<T> source, Func<T, decimal> selector)
    {
        return Extreme(source, selector, true);
    }

    public static decimal Min(ICustomEnumerable<T> source, Func<T, decimal> selector)
    {
        return Extreme(source, selector, false);
    }

    public static double Average(ICustomEnumerable<T> source, Func<T, int> selector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        var sum = 0L;
        var count = 0L;
        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext())
            {
                sum = checked(sum + selector(walker.Current));
                count++;
            }
        }
        finally
        {
            walker.Dispose();
        }

        if (count == 0) throw new InvalidOperationException(NoElements);

        return (double)sum / count;
    }

    public static double Average(ICustomEnumerable<T> source, Func<T, double> selector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        var sum = 0.0;
        var count = 0L;
        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext())
            {
                sum += selector(walker.Current);
                count++;
            }
        }
        finally
        {
            walker.Dispose();
        }

        if (count == 0) throw new InvalidOperationException(NoElements);

        return sum / count;
    }

    public static decimal Average(ICustomEnumerable<T> source, Func<T, decimal> selector)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        var sum = 0m;
        var count = 0L;
        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext())
            {
                sum += selector(walker.Current);
                count++;
            }
        }
        finally
        {
            walker.Dispose();
        }

        if (count == 0) throw new InvalidOperationException(NoElements);

        return sum / count;
    }

    public static ICustomEnumerable<T> Where(ICustomEnumerable<T> source, Func<T, bool> predicate)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (predicate is null) throw new ArgumentNullException("predicate");

        return new CustomWhere<T>(source, predicate);
    }

    // Sets the capacity as the framework's list constructor does.
    public static List<T> ToList(ICustomEnumerable<T> source)
    {
        if (source is null) throw new ArgumentNullException("source");

        var walker = source.GetEnumerator();
        try
        {
            if (!walker.ReportsCount())
            {
                var grown = new List<T>();
                while (walker.MoveNext()) grown.Add(walker.Current);

                return grown;
            }

            var items = Drain(walker);
            var list = new List<T>(items.Length);
            for (var at = 0; at < items.Length; at++) list.Add(items[at]);

            return list;
        }
        finally
        {
            walker.Dispose();
        }
    }

    public static HashSet<T> ToHashSet(IEnumerable<T> source)
    {
        if (source is null) throw new ArgumentNullException("source");

        return new HashSet<T>(source);
    }

    public static T[] ToArray(ICustomEnumerable<T> source)
    {
        if (source is null) throw new ArgumentNullException("source");

        var walker = source.GetEnumerator();
        try
        {
            return Drain(walker);
        }
        finally
        {
            walker.Dispose();
        }
    }

    public static T Last(ICustomEnumerable<T> source)
    {
        return LastOrNone(source, out var found) is var last && found
            ? last
            : throw new InvalidOperationException(NoElements);
    }

    public static T Last(ICustomEnumerable<T> source, Func<T, bool> predicate)
    {
        return LastMatching(source, predicate, out var found) is var last && found
            ? last
            : throw new InvalidOperationException(NoMatch);
    }

    public static T LastOrDefault(ICustomEnumerable<T> source)
    {
        return LastOrNone(source, out _);
    }

    public static T LastOrDefault(ICustomEnumerable<T> source, Func<T, bool> predicate)
    {
        return LastMatching(source, predicate, out _);
    }

    public static T Single(ICustomEnumerable<T> source)
    {
        if (source is null) throw new ArgumentNullException("source");

        var walker = source.GetEnumerator();
        try
        {
            if (!walker.MoveNext()) throw new InvalidOperationException(NoElements);

            var only = walker.Current;
            if (walker.MoveNext()) throw new InvalidOperationException(MoreThanOne);

            return only;
        }
        finally
        {
            walker.Dispose();
        }
    }

    public static T Single(ICustomEnumerable<T> source, Func<T, bool> predicate)
    {
        return OnlyMatching(source, predicate, out var found) is var only && found
            ? only
            : throw new InvalidOperationException(NoMatch);
    }

    public static T SingleOrDefault(ICustomEnumerable<T> source)
    {
        if (source is null) throw new ArgumentNullException("source");

        var walker = source.GetEnumerator();
        try
        {
            if (!walker.MoveNext()) return default!;

            var only = walker.Current;
            if (walker.MoveNext()) throw new InvalidOperationException(MoreThanOne);

            return only;
        }
        finally
        {
            walker.Dispose();
        }
    }

    public static T SingleOrDefault(ICustomEnumerable<T> source, Func<T, bool> predicate)
    {
        return OnlyMatching(source, predicate, out _);
    }

    public static T ElementAt(ICustomEnumerable<T> source, int index)
    {
        return At(source, index, out var found) is var element && found
            ? element
            : throw new ArgumentOutOfRangeException("index");
    }

    public static T ElementAtOrDefault(ICustomEnumerable<T> source, int index)
    {
        return At(source, index, out _);
    }

    public static T Aggregate(ICustomEnumerable<T> source, Func<T, T, T> func)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (func is null) throw new ArgumentNullException("func");

        var walker = source.GetEnumerator();
        try
        {
            if (!walker.MoveNext()) throw new InvalidOperationException(NoElements);

            var result = walker.Current;
            while (walker.MoveNext()) result = func(result, walker.Current);

            return result;
        }
        finally
        {
            walker.Dispose();
        }
    }

    public static ICustomEnumerable<T> Skip(ICustomEnumerable<T> source, int count)
    {
        if (source is null) throw new ArgumentNullException("source");

        return new CustomPartition<T>(source, Math.Max(count, 0), int.MaxValue);
    }

    public static ICustomEnumerable<T> Take(ICustomEnumerable<T> source, int count)
    {
        if (source is null) throw new ArgumentNullException("source");

        return new CustomPartition<T>(source, 0, Math.Max(count, 0));
    }

    public static ICustomEnumerable<T> TakeWhile(ICustomEnumerable<T> source, Func<T, bool> predicate)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (predicate is null) throw new ArgumentNullException("predicate");

        return new CustomWhile<T>(source, predicate, true);
    }

    public static ICustomEnumerable<T> SkipWhile(ICustomEnumerable<T> source, Func<T, bool> predicate)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (predicate is null) throw new ArgumentNullException("predicate");

        return new CustomWhile<T>(source, predicate, false);
    }

    public static ICustomEnumerable<T> Distinct(ICustomEnumerable<T> source)
    {
        if (source is null) throw new ArgumentNullException("source");

        return new CustomDistinct<T>(source);
    }

    public static ICustomEnumerable<T> Concat(ICustomEnumerable<T> first, ICustomEnumerable<T> second)
    {
        if (first is null) throw new ArgumentNullException("first");
        if (second is null) throw new ArgumentNullException("second");

        return new CustomConcat<T>(first, second);
    }

    public static ICustomEnumerable<T> Append(ICustomEnumerable<T> source, T element)
    {
        if (source is null) throw new ArgumentNullException("source");

        return new CustomConcat<T>(source, new CustomRepeat<T>(element, 1));
    }

    public static ICustomEnumerable<T> Prepend(ICustomEnumerable<T> source, T element)
    {
        if (source is null) throw new ArgumentNullException("source");

        return new CustomConcat<T>(new CustomRepeat<T>(element, 1), source);
    }

    public static ICustomEnumerable<T> Union(ICustomEnumerable<T> first, ICustomEnumerable<T> second)
    {
        if (first is null) throw new ArgumentNullException("first");
        if (second is null) throw new ArgumentNullException("second");

        return new CustomDistinct<T>(new CustomConcat<T>(first, second));
    }

    public static ICustomEnumerable<T> Except(ICustomEnumerable<T> first, ICustomEnumerable<T> second)
    {
        if (first is null) throw new ArgumentNullException("first");
        if (second is null) throw new ArgumentNullException("second");

        return new CustomSetFilter<T>(first, second, false);
    }

    public static ICustomEnumerable<T> Intersect(ICustomEnumerable<T> first, ICustomEnumerable<T> second)
    {
        if (first is null) throw new ArgumentNullException("first");
        if (second is null) throw new ArgumentNullException("second");

        return new CustomSetFilter<T>(first, second, true);
    }

    public static ICustomEnumerable<T> Repeat(T element, int count)
    {
        if (count < 0) throw new ArgumentOutOfRangeException("count");

        return new CustomRepeat<T>(element, count);
    }

    public static ICustomEnumerable<T> Reverse(ICustomEnumerable<T> source)
    {
        if (source is null) throw new ArgumentNullException("source");

        return new CustomReverse<T>(source);
    }

    private static decimal Extreme(ICustomEnumerable<T> source, Func<T, decimal> selector, bool greatest)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (selector is null) throw new ArgumentNullException("selector");

        var walker = source.GetEnumerator();
        try
        {
            if (!walker.MoveNext()) throw new InvalidOperationException(NoElements);

            var value = selector(walker.Current);
            while (walker.MoveNext())
            {
                var next = selector(walker.Current);
                if (greatest ? next > value : next < value) value = next;
            }

            return value;
        }
        finally
        {
            walker.Dispose();
        }
    }

    private static T LastOrNone(ICustomEnumerable<T> source, out bool found)
    {
        if (source is null) throw new ArgumentNullException("source");

        var last = default(T)!;
        found = false;
        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext())
            {
                last = walker.Current;
                found = true;
            }
        }
        finally
        {
            walker.Dispose();
        }

        return last;
    }

    private static T LastMatching(ICustomEnumerable<T> source, Func<T, bool> predicate, out bool found)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (predicate is null) throw new ArgumentNullException("predicate");

        var last = default(T)!;
        found = false;
        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext())
            {
                var item = walker.Current;
                if (!predicate(item)) continue;

                last = item;
                found = true;
            }
        }
        finally
        {
            walker.Dispose();
        }

        return last;
    }

    // The predicate runs on every element as in the framework.
    private static T OnlyMatching(ICustomEnumerable<T> source, Func<T, bool> predicate, out bool found)
    {
        if (source is null) throw new ArgumentNullException("source");
        if (predicate is null) throw new ArgumentNullException("predicate");

        var only = default(T)!;
        found = false;
        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext())
            {
                var item = walker.Current;
                if (!predicate(item)) continue;
                if (found) throw new InvalidOperationException(MoreThanOneMatch);

                only = item;
                found = true;
            }
        }
        finally
        {
            walker.Dispose();
        }

        return only;
    }

    private static T[] Drain(ICustomEnumerator<T> walker)
    {
        var items = new T[0];
        var size = 0;
        while (walker.MoveNext())
        {
            if (size == items.Length)
            {
                var bigger = new T[size == 0 ? 4 : size * 2];
                for (var at = 0; at < size; at++) bigger[at] = items[at];

                items = bigger;
            }

            var current = walker.Current;
            items[size] = current;
            size++;
        }

        if (size == items.Length) return items;

        var exact = new T[size];
        for (var at = 0; at < size; at++) exact[at] = items[at];

        return exact;
    }

    // Only struct sequences reach this and no element is null.
    public static string Join(string? separator, ICustomEnumerable<T> values)
    {
        if (values is null) throw new ArgumentNullException("values");

        var text = new StringBuilder();
        var walker = values.GetEnumerator();
        try
        {
            var first = true;
            while (walker.MoveNext())
            {
                if (!first) text.Append(separator);
                first = false;
                text.Append(walker.Current!.ToString());
            }
        }
        finally
        {
            walker.Dispose();
        }

        return text.ToString();
    }

    public static string Join(char separator, ICustomEnumerable<T> values)
    {
        return Join(separator.ToString(), values);
    }

    private static T At(ICustomEnumerable<T> source, int index, out bool found)
    {
        if (source is null) throw new ArgumentNullException("source");

        found = false;
        if (index < 0) return default!;

        var walker = source.GetEnumerator();
        try
        {
            while (walker.MoveNext())
            {
                if (index-- != 0) continue;

                found = true;
                return walker.Current;
            }
        }
        finally
        {
            walker.Dispose();
        }

        return default!;
    }
}
