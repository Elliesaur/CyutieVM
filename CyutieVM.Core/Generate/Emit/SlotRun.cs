using System.Globalization;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>A contiguous run of variant slots.</summary>
internal sealed class SlotRun
{
    private const string Apart = "_s";

    public SlotRun(int first, int count)
    {
        if (first < 0)
            throw new ArgumentOutOfRangeException(
                nameof(first), first, "A run of slots is numbered from nothing or past it.");
        if (count < 1)
            throw new ArgumentOutOfRangeException(
                nameof(count), count, "A run of slots contains at least one reader.");

        First = first;
        Count = count;
    }

    public int First { get; }

    public int Count { get; }

    /// <summary>Returns the name a declaration of one name takes while a slot's emission is open.</summary>
    public static string Qualified(string name, int slot)
    {
        if (name.Length == 0) throw new ArgumentException("A declaration declares a name.", nameof(name));
        if (slot < 0)
            throw new ArgumentOutOfRangeException(
                nameof(slot), slot, "A slot is numbered from nothing or past it.");

        return name + Apart + slot.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Returns the number a position in this run is built under.</summary>
    public int Absolute(int slot)
    {
        if (slot >= 0 && slot < Count) return First + slot;

        throw new ArgumentOutOfRangeException(
            nameof(slot), slot, $"This run contains {Count} readers numbered from {First}.");
    }

    public override string ToString()
    {
        return $"{Count} slots from {First}";
    }
}
