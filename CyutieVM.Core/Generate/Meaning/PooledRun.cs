namespace CyutieVM.Core.Generate.Meaning;

/// <summary>Describes one run of array cells that this build's programs copy from.</summary>
internal sealed class PooledRun
{
    public PooledRun(long position, IReadOnlyList<long> cells)
    {
        Position = position;
        Cells = cells;
    }

    public long Position { get; }

    public IReadOnlyList<long> Cells { get; }
}
