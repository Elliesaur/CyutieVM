namespace CyutieVM.Core.Select.Lowering;

internal sealed class ReferenceKindMap<TKey>
    where TKey : notnull
{
    private readonly Dictionary<TKey, ReferenceKind> _known = [];

    public void Record(TKey value, ReferenceKind kind)
    {
        if (kind == ReferenceKind.Unknown) return;
        _known[value] = kind;
    }

    public void Merge(TKey value, TKey first, TKey second)
    {
        var left = Of(first);
        Record(value, left == Of(second) ? left : ReferenceKind.Unknown);
    }

    public ReferenceKind Of(TKey value)
    {
        return _known.TryGetValue(value, out var kind) ? kind : ReferenceKind.Unknown;
    }
}
