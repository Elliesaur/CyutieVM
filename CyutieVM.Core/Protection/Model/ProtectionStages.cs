namespace CyutieVM.Core.Protection.Model;

/// <summary>The stages each protection runs.</summary>
public sealed class ProtectionStages
{
    /// <summary>Gets a set with no stages for reading what the protections declare.</summary>
    public static ProtectionStages None { get; } = new()
    {
        Erasure = [],
        Dissolution = [],
        Shaping = [],
        Naming = [],
        Diversification = [],
        Shuffling = []
    };

    /// <summary>Gets the names of every stage a protection may run.</summary>
    public static ProtectionStages Known { get; } = new()
    {
        Erasure = StagesFor("metadata stripper", "secret registration stripper", "guard stripper", "interface stripper"),
        Dissolution = StagesFor("reachability walk", "type merger"),
        Shaping = StagesFor(
            "round trip", "inliner", "signature draw", "enum dissolver", "residue check", "engine inliner"),
        Naming = StagesFor("guard survivors", "message stripper", "renamer", "attribute stripper"),
        Diversification = StagesFor(
            "opening shuffler", "engine live masks", "engine image binder", "mba diversifier", "body diversifier",
            "branch hardener", "engine dispersal", "engine split arms", "engine constants", "engine opaque edges",
            "engine encoding", "engine mba", "engine number tricks"),
        Shuffling = StagesFor("member shuffler", "handler layout", "region wrap")
    };

    /// <summary>Gets the stages that remove what describes the copy.</summary>
    public required IReadOnlyList<IProtectionStage> Erasure { get; init; }

    /// <summary>Gets the stages that delete unreachable code and fold what remains.</summary>
    public required IReadOnlyList<IProtectionStage> Dissolution { get; init; }

    /// <summary>Gets the stages that re-express a body and splice what is small.</summary>
    public required IReadOnlyList<IProtectionStage> Shaping { get; init; }

    /// <summary>Gets the stages that choose names and remove what still describes one.</summary>
    public required IReadOnlyList<IProtectionStage> Naming { get; init; }

    /// <summary>Gets the stages that choose a different encoding of the same bodies.</summary>
    public required IReadOnlyList<IProtectionStage> Diversification { get; init; }

    /// <summary>Gets the stages that move the metadata rows an attacker matches on.</summary>
    public required IReadOnlyList<IProtectionStage> Shuffling { get; init; }

    /// <summary>Gets the caller's stages. They run after the compiler's own.</summary>
    public IReadOnlyList<IProtectionStage> Caller { get; init; } = [];

    internal IReadOnlyList<string> Missing()
    {
        List<string> unnamed = [];
        Read("erasure", Erasure, Known.Erasure);
        Read("dissolution", Dissolution, Known.Dissolution);
        Read("shaping", Shaping, Known.Shaping);
        Read("naming", Naming, Known.Naming);
        Read("diversification", Diversification, Known.Diversification);
        Read("shuffling", Shuffling, Known.Shuffling);

        return unnamed;

        void Read(string protection, IReadOnlyList<IProtectionStage> stages, IReadOnlyList<IProtectionStage> named)
        {
            foreach (var stage in stages)
                if (named.All(one => one.Name != stage.Name))
                    unnamed.Add($"{protection}/{stage.Name}");
        }
    }

    private static IReadOnlyList<IProtectionStage> StagesFor(params string[] names)
    {
        return [.. names.Select(name => new StubStage(name))];
    }
}
