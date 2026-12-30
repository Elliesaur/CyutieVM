namespace CyutieVM.Core.Passes;

internal sealed class PassPipeline
{
    public const int DefaultMaxRounds = 8;

    public PassPipeline(IReadOnlyList<IPass> passes, int maxRounds = DefaultMaxRounds)
    {
        Passes = passes;
        MaxRounds = maxRounds;
    }

    public IReadOnlyList<IPass> Passes { get; }

    public int MaxRounds { get; }
}
