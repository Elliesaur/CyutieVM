namespace CyutieVM.Core.Generate.Meaning;

/// <summary>Lists where control goes after an operation.</summary>
internal sealed class MeaningControl
{
    public MeaningControl(IReadOnlyList<(int Target, MeaningValue? Condition, bool WhenSet)> successors)
    {
        Successors = successors;
    }

    public static MeaningControl None { get; } = new([]);

    public IReadOnlyList<(int Target, MeaningValue? Condition, bool WhenSet)> Successors { get; }
}
