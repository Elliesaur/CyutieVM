namespace CyutieVM.Core.Generate.Meaning;

/// <summary>Numbers the positions of the programs of one engine as one run.</summary>
internal sealed class ProgramLayout
{
    private readonly Dictionary<int, int> _before;

    private ProgramLayout(Dictionary<int, int> before, int stated)
    {
        _before = before;
        OperationCount = stated;
    }

    public static ProgramLayout None { get; } = new([], 0);

    public int OperationCount { get; }

    /// <summary>Places each program at its numbered position.</summary>
    public static ProgramLayout Of(IReadOnlyCollection<MeaningProgram> programs)
    {
        Dictionary<int, int> held = [];
        foreach (var program in programs) held[program.Id] = program.Operations.Count;

        Dictionary<int, int> before = [];
        var stated = 0;
        foreach (var position in held.Keys.Order())
        {
            before[position] = stated;
            stated += held[position];
        }

        return new ProgramLayout(before, stated);
    }

    /// <summary>
    ///     Returns the number of operations in the programs before one. Throws for a program that is not placed.
    /// </summary>
    public int Before(int program)
    {
        return _before.TryGetValue(program, out var stated)
            ? stated
            : throw new ArgumentOutOfRangeException(
                nameof(program),
                $"Program {program} is not one of the {_before.Count} this engine writes. Where it begins is not "
                + "recorded.");
    }
}
