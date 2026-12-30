using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Describes where one value lives under the Store form that placed it.</summary>
internal sealed class ValuePlacement
{
    private readonly ulong[] _at;

    public ValuePlacement(MeaningValue value, string where, ulong at)
        : this(value, where, [at])
    {
    }

    public ValuePlacement(MeaningValue value, string where, IReadOnlyList<ulong> at)
    {
        if (where.Length == 0)
            throw new ArgumentException("A placement must name the class of location that holds the value.", nameof(where));
        if (at.Count == 0)
            throw new ArgumentException("A placement needs at least one value to locate it by.", nameof(at));

        Value = value;
        Where = where;
        _at = [.. at];
    }

    public MeaningValue Value { get; }

    /// <summary>Gets the form's own name for the class of location that contains the value.</summary>
    public string Where { get; }

    /// <summary>Gets the values the placing form reads to find the location.</summary>
    public IReadOnlyList<ulong> At => _at;

    /// <summary>Returns the single value of a placement that has only one.</summary>
    public ulong Word()
    {
        return _at.Length == 1
            ? _at[0]
            : throw new InvalidOperationException(
                $"This placement locates its position by {_at.Length} values and has no single value.");
    }

    public override string ToString()
    {
        return $"value {Value.Id} at {Where} {string.Join(",", _at)}";
    }
}
