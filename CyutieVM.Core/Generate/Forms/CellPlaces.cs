namespace CyutieVM.Core.Generate.Forms;

/// <summary>Specifies where the cells of a memory layout are in its arrays.</summary>
internal enum CellPlaces
{
    /// <summary>Keeps every cell at its own index.</summary>
    Fixed,

    /// <summary>Moves the cells of every group by one pattern that is drawn in each run.</summary>
    Turned,

    /// <summary>Shuffles every group by a pattern of its own that is drawn in each run.</summary>
    Shuffled
}
