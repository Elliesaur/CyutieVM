namespace CyutieVM.Core.Generate.Meaning;

/// <summary>Locates the two cells of a state machine the drive reads beside the program the machine runs.</summary>
internal sealed record MachineCells
{
    public MachineCells(int record, int state)
    {
        Record = record;
        State = state;
    }

    /// <summary>Gets the offset of the cell referring to the record that stores the stopped activation.</summary>
    public int Record { get; }

    /// <summary>Gets the offset of the cell containing the machine's state.</summary>
    public int State { get; }
}
