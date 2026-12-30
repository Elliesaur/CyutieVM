namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's two element tuple class over an element the engine owns.</summary>
internal sealed class CustomReferenceTuple2<T1, T2>
{
    public CustomReferenceTuple2(T1 item1, T2 item2)
    {
        Item1 = item1;
        Item2 = item2;
    }

    public T1 Item1 { get; }

    public T2 Item2 { get; }

    public static CustomReferenceTuple2<T1, T2> Create(T1 item1, T2 item2)
    {
        return new CustomReferenceTuple2<T1, T2>(item1, item2);
    }

    public static void Deconstruct(CustomReferenceTuple2<T1, T2> value, out T1 item1, out T2 item2)
    {
        if (value is null) throw new ArgumentNullException("value");

        item1 = value.Item1;
        item2 = value.Item2;
    }

    public override bool Equals(object? obj)
    {
        return obj is CustomReferenceTuple2<T1, T2> other
               && EqualityComparer<T1>.Default.Equals(Item1, other.Item1)
               && EqualityComparer<T2>.Default.Equals(Item2, other.Item2);
    }

    public override int GetHashCode()
    {
        var hash = 17;
        hash = (hash * 31) + (Item1 is null ? 0 : EqualityComparer<T1>.Default.GetHashCode(Item1));
        hash = (hash * 31) + (Item2 is null ? 0 : EqualityComparer<T2>.Default.GetHashCode(Item2));

        return hash;
    }

    public override string ToString()
    {
        return "(" + Item1?.ToString() + ", " + Item2?.ToString() + ")";
    }
}
