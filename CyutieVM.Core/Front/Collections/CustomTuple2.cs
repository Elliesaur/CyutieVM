namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's two element value tuple.</summary>
internal struct CustomTuple2<T1, T2>
{
    public T1 Item1;

    public T2 Item2;

    public CustomTuple2(T1 item1, T2 item2)
    {
        Item1 = item1;
        Item2 = item2;
    }

    public bool Equals(CustomTuple2<T1, T2> other)
    {
        return EqualityComparer<T1>.Default.Equals(Item1, other.Item1)
               && EqualityComparer<T2>.Default.Equals(Item2, other.Item2);
    }

    public int CompareTo(CustomTuple2<T1, T2> other)
    {
        var order = Comparer<T1>.Default.Compare(Item1, other.Item1);
        if (order != 0) return order;

        order = Comparer<T2>.Default.Compare(Item2, other.Item2);

        return order;
    }

    public override int GetHashCode()
    {
        var hash = 17;
        hash = (hash * 31) + EqualityComparer<T1>.Default.GetHashCode(Item1!);
        hash = (hash * 31) + EqualityComparer<T2>.Default.GetHashCode(Item2!);

        return hash;
    }

    public override string ToString()
    {
        return "(" + Item1?.ToString() + ", " + Item2?.ToString() + ")";
    }
}
