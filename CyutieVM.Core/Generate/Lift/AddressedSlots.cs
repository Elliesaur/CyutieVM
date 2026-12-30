namespace CyutieVM.Core.Generate.Lift;

/// <summary>
///     Describes which frame slots have their address passed by one method and where each sits in its run.
/// </summary>
internal sealed class AddressedSlots
{
    private readonly IReadOnlyDictionary<int, int> _positions;
    private readonly IReadOnlyDictionary<int, int> _reaches;

    private AddressedSlots(
        IReadOnlyDictionary<int, int> positions, IReadOnlyDictionary<int, int> reaches, int runLength)
    {
        _positions = positions;
        _reaches = reaches;
        RunLength = runLength;
    }

    public static AddressedSlots None { get; } = new(new Dictionary<int, int>(), new Dictionary<int, int>(), 0);

    public int RunLength { get; }

    /// <summary>Lays out the addressed slots. Each extends to its widest displacement.</summary>
    public static AddressedSlots Of(IReadOnlyDictionary<int, int> reaches)
    {
        if (reaches.Count == 0) return None;

        Dictionary<int, int> positions = [];
        var next = 0;
        foreach (var slot in reaches.Keys.Order())
        {
            positions[slot] = next;
            next += 1 + reaches[slot];
        }

        return new AddressedSlots(positions, reaches, next);
    }

    public bool Addresses(int slot)
    {
        return _positions.ContainsKey(slot);
    }

    /// <summary>Returns the position of a slot in the run or <c>null</c> if its address is not passed on.</summary>
    public int? At(int slot)
    {
        return _positions.TryGetValue(slot, out var position) ? position : null;
    }

    /// <summary>Returns the slot whose address reaches one cell or <c>null</c> if none does.</summary>
    public int? SlotReaching(int cell)
    {
        foreach (var (slot, reach) in _reaches)
            if (cell >= slot && cell <= slot + reach)
                return slot;

        return null;
    }
}
