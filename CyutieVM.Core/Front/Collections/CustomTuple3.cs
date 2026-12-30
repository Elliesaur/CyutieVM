namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's three element value tuple.</summary>
internal struct CustomTuple3<T1, T2, T3>
{
    public T1 Item1;

    public T2 Item2;

    public T3 Item3;

    public CustomTuple3(T1 item1, T2 item2, T3 item3)
    {
        Item1 = item1;
        Item2 = item2;
        Item3 = item3;
    }

    public bool Equals(CustomTuple3<T1, T2, T3> other)
    {
        return EqualityComparer<T1>.Default.Equals(Item1, other.Item1)
               && EqualityComparer<T2>.Default.Equals(Item2, other.Item2)
               && EqualityComparer<T3>.Default.Equals(Item3, other.Item3);
    }

    public int CompareTo(CustomTuple3<T1, T2, T3> other)
    {
        var order = Comparer<T1>.Default.Compare(Item1, other.Item1);
        if (order != 0) return order;

        order = Comparer<T2>.Default.Compare(Item2, other.Item2);
        if (order != 0) return order;

        order = Comparer<T3>.Default.Compare(Item3, other.Item3);

        return order;
    }

    public override int GetHashCode()
    {
        var hash = 17;
        hash = (hash * 31) + EqualityComparer<T1>.Default.GetHashCode(Item1!);
        hash = (hash * 31) + EqualityComparer<T2>.Default.GetHashCode(Item2!);
        hash = (hash * 31) + EqualityComparer<T3>.Default.GetHashCode(Item3!);

        return hash;
    }

    public override string ToString()
    {
        return "(" + Item1?.ToString() + ", " + Item2?.ToString() + ", " + Item3?.ToString() + ")";
    }
}
