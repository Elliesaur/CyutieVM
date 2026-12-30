namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's seven element value tuple.</summary>
internal struct CustomTuple7<T1, T2, T3, T4, T5, T6, T7>
{
    public T1 Item1;

    public T2 Item2;

    public T3 Item3;

    public T4 Item4;

    public T5 Item5;

    public T6 Item6;

    public T7 Item7;

    public CustomTuple7(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5, T6 item6, T7 item7)
    {
        Item1 = item1;
        Item2 = item2;
        Item3 = item3;
        Item4 = item4;
        Item5 = item5;
        Item6 = item6;
        Item7 = item7;
    }

    public bool Equals(CustomTuple7<T1, T2, T3, T4, T5, T6, T7> other)
    {
        return EqualityComparer<T1>.Default.Equals(Item1, other.Item1)
               && EqualityComparer<T2>.Default.Equals(Item2, other.Item2)
               && EqualityComparer<T3>.Default.Equals(Item3, other.Item3)
               && EqualityComparer<T4>.Default.Equals(Item4, other.Item4)
               && EqualityComparer<T5>.Default.Equals(Item5, other.Item5)
               && EqualityComparer<T6>.Default.Equals(Item6, other.Item6)
               && EqualityComparer<T7>.Default.Equals(Item7, other.Item7);
    }

    public int CompareTo(CustomTuple7<T1, T2, T3, T4, T5, T6, T7> other)
    {
        var order = Comparer<T1>.Default.Compare(Item1, other.Item1);
        if (order != 0) return order;

        order = Comparer<T2>.Default.Compare(Item2, other.Item2);
        if (order != 0) return order;

        order = Comparer<T3>.Default.Compare(Item3, other.Item3);
        if (order != 0) return order;

        order = Comparer<T4>.Default.Compare(Item4, other.Item4);
        if (order != 0) return order;

        order = Comparer<T5>.Default.Compare(Item5, other.Item5);
        if (order != 0) return order;

        order = Comparer<T6>.Default.Compare(Item6, other.Item6);
        if (order != 0) return order;

        order = Comparer<T7>.Default.Compare(Item7, other.Item7);

        return order;
    }

    public override int GetHashCode()
    {
        var hash = 17;
        hash = (hash * 31) + EqualityComparer<T1>.Default.GetHashCode(Item1!);
        hash = (hash * 31) + EqualityComparer<T2>.Default.GetHashCode(Item2!);
        hash = (hash * 31) + EqualityComparer<T3>.Default.GetHashCode(Item3!);
        hash = (hash * 31) + EqualityComparer<T4>.Default.GetHashCode(Item4!);
        hash = (hash * 31) + EqualityComparer<T5>.Default.GetHashCode(Item5!);
        hash = (hash * 31) + EqualityComparer<T6>.Default.GetHashCode(Item6!);
        hash = (hash * 31) + EqualityComparer<T7>.Default.GetHashCode(Item7!);

        return hash;
    }

    public override string ToString()
    {
        return "(" + Item1?.ToString() + ", " + Item2?.ToString() + ", " + Item3?.ToString()
               + ", " + Item4?.ToString() + ", " + Item5?.ToString() + ", " + Item6?.ToString()
               + ", " + Item7?.ToString() + ")";
    }
}
