using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Describes what one operation does on the run of pushed values.</summary>
internal sealed class OperandStackStep
{
    public required IReadOnlyDictionary<MeaningValue, (int Slot, int Depth)> Reads { get; init; }

    /// <summary>Gets how many entries are removed from the run once every operand is read.</summary>
    public required int Drops { get; init; }

    /// <summary>Gets the slot of the entry copied before the operands are read or <see langword="null" />.</summary>
    public int? CopyOf { get; init; }

    /// <summary>
    ///     Gets the slot of the newest entry if it swaps places with the one below it before the operands are read.
    /// </summary>
    public int? SwapOf { get; init; }

    public MeaningValue? Pushes { get; init; }

    public int PushSlot { get; init; }
}
