namespace CyutieVM.Core.Protection.Model;

/// <summary>A named protection made of ordered stages.</summary>
public sealed class Protection : IProtection
{
    /// <summary>Initializes a protection.</summary>
    /// <param name="name">The name a plan uses to select it.</param>
    /// <param name="rank">What it changes.</param>
    /// <param name="phase">What it acts on.</param>
    /// <param name="repeatable">Whether running it again does more than running it once.</param>
    /// <param name="after">The names of the protections it must follow.</param>
    /// <param name="stages">The stages in the order they run.</param>
    /// <exception cref="ArgumentNullException">Occurs when any reference argument is <c>null</c>.</exception>
    public Protection(
        string name,
        ProtectionRank rank,
        ProtectionPhase phase,
        bool repeatable,
        IReadOnlyList<string> after,
        IReadOnlyList<IProtectionStage> stages)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Rank = rank;
        Phase = phase;
        Repeatable = repeatable;
        After = after ?? throw new ArgumentNullException(nameof(after));
        Stages = stages ?? throw new ArgumentNullException(nameof(stages));
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public ProtectionRank Rank { get; }

    /// <inheritdoc />
    public ProtectionPhase Phase { get; }

    /// <inheritdoc />
    public bool Repeatable { get; }

    /// <inheritdoc />
    public IReadOnlyList<string> After { get; }

    /// <inheritdoc />
    public IReadOnlyList<IProtectionStage> Stages { get; }
}
