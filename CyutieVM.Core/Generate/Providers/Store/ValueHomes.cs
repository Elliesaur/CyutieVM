namespace CyutieVM.Core.Generate.Providers.Store;

internal sealed class ValueHomes<TValue>
    where TValue : notnull
{
    public required IReadOnlyDictionary<TValue, byte> Registers { get; init; }

    public IReadOnlyDictionary<TValue, int> Cells { get; init; } = new Dictionary<TValue, int>();

    public int CellsUsed { get; init; }

    public IReadOnlyDictionary<TValue, int> PreserveCells { get; init; } = new Dictionary<TValue, int>();

    /// <summary>Gets the register values saved across each value that clobbers the file.</summary>
    public IReadOnlyDictionary<TValue, IReadOnlyList<TValue>> PreservedAt { get; init; } =
        new Dictionary<TValue, IReadOnlyList<TValue>>();
}
