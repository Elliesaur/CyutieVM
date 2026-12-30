namespace CyutieVM.Core.Generate.Executed;

/// <summary>One executed program read as the sequence a pattern is learned over.</summary>
internal sealed class PatternSequence
{
    public PatternSequence(
        IReadOnlyList<string> keys,
        IReadOnlyList<bool> joins,
        IReadOnlyList<int> weights,
        Func<int, int, int> passCost)
    {
        PassCost = passCost;
        Keys = keys;
        Joins = joins;
        Weights = weights;
    }

    /// <summary>
    /// Gets the stores and loads a run saves inside its handler. It takes the run's start and operation count.
    /// </summary>
    public Func<int, int, int> PassCost { get; }

    public IReadOnlyList<string> Keys { get; }

    /// <summary>Gets whether each operation may run together with the operation after it.</summary>
    public IReadOnlyList<bool> Joins { get; }

    /// <summary>Gets the weight of each position. It grows with loop depth.</summary>
    public IReadOnlyList<int> Weights { get; }
}
