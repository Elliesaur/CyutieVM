namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's three element tuple class over an element the engine owns.</summary>
internal sealed class CustomReferenceTuple3<T1, T2, T3>
{
    public CustomReferenceTuple3(T1 item1, T2 item2, T3 item3)
    {
        Item1 = item1;
        Item2 = item2;
        Item3 = item3;
    }

    public T1 Item1 { get; }

    public T2 Item2 { get; }

    public T3 Item3 { get; }

    public static CustomReferenceTuple3<T1, T2, T3> Create(T1 item1, T2 item2, T3 item3)
    {
        return new CustomReferenceTuple3<T1, T2, T3>(item1, item2, item3);
    }

    public static void Deconstruct(CustomReferenceTuple3<T1, T2, T3> value, out T1 item1, out T2 item2, out T3 item3)
    {
        if (value is null) throw new ArgumentNullException("value");

        item1 = value.Item1;
        item2 = value.Item2;
        item3 = value.Item3;
    }

    public override bool Equals(object? obj)
    {
        return obj is CustomReferenceTuple3<T1, T2, T3> other
               && EqualityComparer<T1>.Default.Equals(Item1, other.Item1)
               && EqualityComparer<T2>.Default.Equals(Item2, other.Item2)
               && EqualityComparer<T3>.Default.Equals(Item3, other.Item3);
    }

    public override int GetHashCode()
    {
        var hash = 17;
        hash = (hash * 31) + (Item1 is null ? 0 : EqualityComparer<T1>.Default.GetHashCode(Item1));
        hash = (hash * 31) + (Item2 is null ? 0 : EqualityComparer<T2>.Default.GetHashCode(Item2));
        hash = (hash * 31) + (Item3 is null ? 0 : EqualityComparer<T3>.Default.GetHashCode(Item3));

        return hash;
    }

    public override string ToString()
    {
        return "(" + Item1?.ToString() + ", " + Item2?.ToString() + ", " + Item3?.ToString() + ")";
    }
}
