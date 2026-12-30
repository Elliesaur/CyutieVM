using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Executed;

/// <summary>Describes how a build's executed programs are stored and run.</summary>
internal sealed record ExecutedKnobs
{
    public static ExecutedKnobs Plain { get; } = new();

    /// <summary>Gets the effects without a handler. A program that uses one is not executed.</summary>
    public IReadOnlySet<MeaningEffect> Withheld { get; init; } = new HashSet<MeaningEffect>();

    /// <summary>
    /// Gets the maximum number of kinds including bodies and learned patterns. <c>null</c> means no bound.
    /// </summary>
    public int? Widest { get; init; }

    /// <summary>Gets the number of handlers per kind. Each reads the record fields in its own order.</summary>
    public int Bodies { get; init; } = 1;

    /// <summary>
    /// Gets the maximum number of learned patterns. Each becomes a kind that runs consecutive operations.
    /// </summary>
    public int Patterns { get; init; }

    /// <summary>Gets the maximum number of operations one learned pattern runs.</summary>
    public int LongestPattern { get; init; } = 6;

    /// <summary>
    /// Gets a value indicating whether kinds are numbered in the order they are met. Otherwise they are numbered by a
    /// random choice.
    /// </summary>
    public bool Canonical { get; init; }

    /// <summary>
    /// Gets a value indicating whether a record is written back under its next turn each time it is run.
    /// </summary>
    public bool Rotates { get; init; }
}
