namespace CyutieVM.Core.Generate.Meaning;

/// <summary>Locates the cell of a state machine that the drive reads beside the program the machine runs.</summary>
internal sealed record MachineCells
{
    public MachineCells(int record)
    {
        Record = record;
    }

    /// <summary>Gets the offset of the cell referring to the record that stores the stopped activation.</summary>
    public int Record { get; }
}
