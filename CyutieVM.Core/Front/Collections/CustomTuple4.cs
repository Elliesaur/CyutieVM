namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's four element value tuple.</summary>
internal struct CustomTuple4<T1, T2, T3, T4>
{
    public T1 Item1;

    public T2 Item2;

    public T3 Item3;

    public T4 Item4;

    public CustomTuple4(T1 item1, T2 item2, T3 item3, T4 item4)
    {
        Item1 = item1;
        Item2 = item2;
        Item3 = item3;
        Item4 = item4;
    }

    public bool Equals(CustomTuple4<T1, T2, T3, T4> other)
    {
        return EqualityComparer<T1>.Default.Equals(Item1, other.Item1)
               && EqualityComparer<T2>.Default.Equals(Item2, other.Item2)
               && EqualityComparer<T3>.Default.Equals(Item3, other.Item3)
               && EqualityComparer<T4>.Default.Equals(Item4, other.Item4);
    }

    public int CompareTo(CustomTuple4<T1, T2, T3, T4> other)
    {
        var order = Comparer<T1>.Default.Compare(Item1, other.Item1);
        if (order != 0) return order;

        order = Comparer<T2>.Default.Compare(Item2, other.Item2);
        if (order != 0) return order;

        order = Comparer<T3>.Default.Compare(Item3, other.Item3);
        if (order != 0) return order;

        order = Comparer<T4>.Default.Compare(Item4, other.Item4);

        return order;
    }

    public override int GetHashCode()
    {
        var hash = 17;
        hash = (hash * 31) + EqualityComparer<T1>.Default.GetHashCode(Item1!);
        hash = (hash * 31) + EqualityComparer<T2>.Default.GetHashCode(Item2!);
        hash = (hash * 31) + EqualityComparer<T3>.Default.GetHashCode(Item3!);
        hash = (hash * 31) + EqualityComparer<T4>.Default.GetHashCode(Item4!);

        return hash;
    }

    public override string ToString()
    {
        return "(" + Item1?.ToString() + ", " + Item2?.ToString() + ", " + Item3?.ToString()
               + ", " + Item4?.ToString() + ")";
    }
}
