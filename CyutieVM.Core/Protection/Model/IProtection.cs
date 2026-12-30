namespace CyutieVM.Core.Protection.Model;

/// <summary>A named protection made of ordered stages.</summary>
public interface IProtection
{
    /// <summary>Gets the name that a plan uses to select this protection.</summary>
    string Name { get; }

    /// <summary>Gets what this changes.</summary>
    ProtectionRank Rank { get; }

    /// <summary>Gets what this acts on.</summary>
    ProtectionPhase Phase { get; }

    /// <summary>Gets whether running this more than once does more than running it once.</summary>
    bool Repeatable { get; }

    /// <summary>Gets the names of the protections this must follow.</summary>
    IReadOnlyList<string> After { get; }

    /// <summary>Gets the stages in the order they run.</summary>
    IReadOnlyList<IProtectionStage> Stages { get; }
}
