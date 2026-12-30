namespace CyutieVM.Core.Compile.Residue;

/// <summary>What one value depends on and whether it has gone round a loop.</summary>
internal sealed class ResidueFact
{
    public ResidueFact(IReadOnlySet<ResidueSource> sources, bool carried)
    {
        Sources = sources;
        GrowsInLoop = carried;
    }

    public static ResidueFact Empty { get; } = new(new HashSet<ResidueSource>(), false);

    public IReadOnlySet<ResidueSource> Sources { get; }

    /// <summary>Gets whether going round a loop has given the value more than any single site could.</summary>
    public bool GrowsInLoop { get; }
}
