using CyutieVM.Core.Select;
using CyutieVM.Core.Select.Sets;

namespace CyutieVM.Core.Compile.Options;

/// <summary>Represents the facts that an instruction set is described from.</summary>
internal sealed record EngineDescription
{
    public ulong Seed { get; init; }

    /// <summary>Gets whether the set is chosen. The default set is used otherwise.</summary>
    public bool IsSeeded { get; init; }

    public int Level { get; init; }

    public NestingMode Nesting { get; init; }

    public bool ReachesLevel { get; init; }

    /// <summary>Gets the requested operations without the ones a level depends on.</summary>
    public IReadOnlyList<string> RequestedOperations { get; init; } = [];

    public int ReservedPositions { get; init; }

    /// <summary>Gets the runs fused into operations or <c>null</c> when no census has been taken.</summary>
    public FusionPlan? FusionPlan { get; init; }

    public EngineEnvelope Envelope { get; init; } = EngineEnvelope.Anything;

    public IReadOnlyList<string> Requires =>
        ReachesLevel
            ? [.. Isa.RequiredOperations, .. RequestedOperations.Where(one => !Isa.RequiredOperations.Contains(one, StringComparer.Ordinal))]
            : RequestedOperations.Contains(Isa.Overwrite, StringComparer.Ordinal)
                ? RequestedOperations
                : [Isa.Overwrite, .. RequestedOperations];

    public bool Narrow =>
        (Nesting == NestingMode.True && Level == CompileOptions.HostRunLevel) || !IsInterpreted;

    public bool IsInterpreted => ReachesLevel || RequestedOperations.Count > 0;

    /// <summary>Determines equality with the lists and the plan compared by value.</summary>
    public bool Equals(EngineDescription? other)
    {
        return other is not null
               && Seed == other.Seed
               && IsSeeded == other.IsSeeded
               && Level == other.Level
               && Nesting == other.Nesting
               && ReachesLevel == other.ReachesLevel
               && ReservedPositions == other.ReservedPositions
               && RequestedOperations.SequenceEqual(other.RequestedOperations, StringComparer.Ordinal)
               && Equals(FusionPlan, other.FusionPlan)
               && Envelope.Equals(other.Envelope);
    }

    public override int GetHashCode()
    {
        var held = new HashCode();
        held.Add(Seed);
        held.Add(IsSeeded);
        held.Add(Level);
        held.Add(Nesting);
        held.Add(ReachesLevel);
        held.Add(ReservedPositions);
        foreach (var one in RequestedOperations) held.Add(one, StringComparer.Ordinal);
        held.Add(FusionPlan);
        held.Add(Envelope);

        return held.ToHashCode();
    }

    public EngineDescription AtLevel(int level)
    {
        return this with { Level = level };
    }

    /// <summary>Chooses the set this describes. Every call chooses it again.</summary>
    public SetDefinition Describe()
    {
        if (!IsSeeded) return MachineInstructionSet.Definition;

        var table = Narrow
            ? InstructionSetSelector.MostEncodingsShown
            : InstructionSetSelector.MostEncodings;

        if (Envelope.Widest is { } widest) table = Math.Min(table, widest);

        // This is checked before the retries because every retry would fail the same way.
        if (Envelope.GetUnsatisfiableReason(Requires, InstructionSetSelector.FewestEncodings) is { } unsatisfiable)
            throw new NotSupportedException(
                $"No engine can be chosen for level {Level} inside this envelope because {unsatisfiable}.");

        var chosen = InstructionSetSelector.FromSeed(
            Seed, Level, raising: true, Requires, Envelope.Withheld, table - ReservedPositions);

        return FusionPlan is { } fused ? chosen.With(fused.Operations) : chosen;
    }

    public SetDefinition? Built()
    {
        return IsSeeded ? Describe() : null;
    }
}
