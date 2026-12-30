namespace CyutieVM.Core.Vm.TinyVm;

/// <summary>One generated shape's fetch loop over the state that a run modifies.</summary>
/// <param name="a">The packed instruction values. They are sealed for the shape that reads them.</param>
/// <param name="df">Each instruction's destination offset.</param>
/// <param name="sf">Each instruction's source offset.</param>
/// <param name="dv">Each instruction's destination literal.</param>
/// <param name="sv">Each instruction's source literal.</param>
/// <param name="r">The masked register file.</param>
/// <param name="m">The masked band at or above the frame ceiling that every thread shares.</param>
/// <param name="fr">This thread's masked frames below the frame ceiling.</param>
/// <param name="tabs">The packed dispatch permutations.</param>
/// <param name="zero">The register that reads as zero.</param>
/// <param name="pc">Where to begin.</param>
/// <param name="lo">The first instruction of the region this shape owns.</param>
/// <param name="hi">One past its last.</param>
/// <param name="rn">The index of that region. Its key schedule is addressed by it.</param>
/// <param name="host">The entry point a host call leaves through.</param>
/// <returns>Where control left the region or the halt sentinel.</returns>
public delegate int ShapeRun(
    long[] a,
    int[] df,
    int[] sf,
    long[] dv,
    long[] sv,
    long[] r,
    long[] m,
    long[] fr,
    long[] tabs,
    int zero,
    int pc,
    int lo,
    int hi,
    int rn,
    object? host);
