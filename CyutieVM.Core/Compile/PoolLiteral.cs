using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile;

/// <summary>A string or a run of array cells in the constant pool.</summary>
internal sealed class PoolLiteral : IEquatable<PoolLiteral>
{
    private readonly int _hash;

    private PoolLiteral(string? text, long[]? cells)
    {
        Text = text;
        Cells = cells;

        var hash = new HashCode();
        if (text is not null)
        {
            hash.Add(text, StringComparer.Ordinal);
        }
        else
        {
            hash.Add(cells!.Length);
            foreach (var cell in cells!) hash.Add(cell);
        }

        _hash = hash.ToHashCode();
    }

    public string? Text { get; }

    public IReadOnlyList<long>? Cells { get; }

    public int Extent => Text is null ? Cells!.Count : TextLayout.ExtentOf(Text);

    public static PoolLiteral OfText(string text)
    {
        return new PoolLiteral(text, null);
    }

    public static PoolLiteral OfCells(IReadOnlyList<long> cells)
    {
        return new PoolLiteral(null, [.. cells]);
    }

    public bool Equals(PoolLiteral? other)
    {
        if (other is null || _hash != other._hash) return false;

        return Text is not null
            ? string.Equals(Text, other.Text, StringComparison.Ordinal)
            : other.Cells is not null && Cells!.SequenceEqual(other.Cells);
    }

    public override bool Equals(object? obj)
    {
        return Equals(obj as PoolLiteral);
    }

    public override int GetHashCode()
    {
        return _hash;
    }
}
