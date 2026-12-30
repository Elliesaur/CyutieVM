using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Describes the cell a dispatch reads and the cell values each path dependent arm accepts.</summary>
internal sealed class PathedArms
{
    public PathedArms(MeaningValue cell, IReadOnlyDictionary<long, IReadOnlyList<long>> accepted)
    {
        Cell = cell;
        Accepted = accepted;
    }

    public MeaningValue Cell { get; }

    /// <summary>Gets the accepted cell values for the number each arm uses.</summary>
    public IReadOnlyDictionary<long, IReadOnlyList<long>> Accepted { get; }
}
