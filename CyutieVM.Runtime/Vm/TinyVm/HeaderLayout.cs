namespace CyutieVM.Core.Vm.TinyVm;

/// <summary>Represents the header cell of each image field as chosen per build.</summary>
public sealed class HeaderLayout
{
    private const ulong Domain = 0x48_45_41_44_45_52_4C_41UL;

    private readonly int[] _bands;
    private readonly int[] _cells;

    private HeaderLayout(int[] cells, int[] bands)
    {
        _cells = cells;
        _bands = bands;
    }

    /// <summary>Gets the default layout.</summary>
    public static HeaderLayout Canonical { get; } = new(IdentityOrder(Image.HeaderCells), IdentityOrder(Image.InstructionBands));

    /// <summary>Gets the header cell of one field.</summary>
    /// <param name="field">The field number.</param>
    /// <returns>The cell counted from the image's base.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Occurs when no such field exists.</exception>
    public int CellOf(int field)
    {
#if VMGUARDS
        if (field < 0 || field >= _cells.Length)
            throw new ArgumentOutOfRangeException(
                nameof(field), field, "An image header holds no such field.");
#endif

        return _cells[field];
    }

    /// <summary>Gets the position of one field's instruction band.</summary>
    /// <param name="field">The band number counted from the word band at zero.</param>
    /// <returns>The band position counted from the first band of the image.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Occurs when no such band exists.</exception>
    public int Band(int field)
    {
#if VMGUARDS
        if (field < 0 || field >= _bands.Length)
            throw new ArgumentOutOfRangeException(
                nameof(field), field, "An image lays no such instruction band.");
#endif

        return _bands[field];
    }

    /// <summary>Chooses the image layout for a build.</summary>
    /// <param name="buildSeed">The build seed. Zero selects the default layout.</param>
    /// <returns>The layout for the build.</returns>
    public static HeaderLayout FromSeed(ulong buildSeed)
    {
        if (buildSeed == 0) return Canonical;

        var state = buildSeed ^ Domain;
        var cells = ShuffleOrder(Image.HeaderCells, buildSeed, ref state);
        var bands = ShuffleOrder(Image.InstructionBands, buildSeed, ref state);

        return new HeaderLayout(cells, bands);
    }

    private static int[] ShuffleOrder(int many, ulong seed, ref ulong state)
    {
        var order = IdentityOrder(many);
        for (var i = order.Length - 1; i > 0; i--)
        {
            state = Mix(state, seed);
            var j = (int)(state % (ulong)(i + 1));
            (order[i], order[j]) = (order[j], order[i]);
        }

        return order;
    }

    private static int[] IdentityOrder(int many)
    {
        var order = new int[many];
        for (var i = 0; i < order.Length; i++) order[i] = i;

        return order;
    }

    private static ulong Mix(ulong state, ulong seed)
    {
        return Key.Mix(state, Key.Step(seed), Key.First(seed), Key.Second(seed));
    }
}
