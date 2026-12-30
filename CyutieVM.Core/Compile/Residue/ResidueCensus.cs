namespace CyutieVM.Core.Compile.Residue;

internal sealed record ResidueCensus(
    IReadOnlyList<ComparedResidue> Compares,
    IReadOnlyList<ComputedResidue> Values)
{
    public int Narrow => Compares.Count(compare => compare.Narrow);

    public int NarrowEqualities => Compares.Count(compare => compare is { Narrow: true, Equality: true });

    public int Widenable => Compares.Count(compare => compare.Widens);

    public int Manufacturable => Compares.Count(compare => compare.WidensFromMethod);

    public int FromArgument => Compares.Count(compare => compare.WidensFromArgument);

    public int NarrowValues => Values.Count(value => value.Narrow);

    public int ReachableCount => Compares.Count(compare => compare.Inputs > 0);
}
