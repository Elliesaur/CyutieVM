namespace CyutieVM.Core.Compile.Describing;

/// <summary>Describes how a region's key state advances.</summary>
internal static class DispatchStateDescription
{
    public const string State = "state";

    public const string Region = "region";

    private const long Spread = unchecked((long)0xAC25E152ECBC26BBUL);

    public static Derivation Expression { get; } =
        MixingDescription.Of(Derivation.Reads(State), "advance");

    /// <summary>Gets the derivation of a region's first state.</summary>
    public static Derivation Opening { get; } =
        MixingDescription.Of(
            Derivation.Of(
                DerivationOperator.Add,
                Derivation.Reads(MixingDescription.Step + "Seed"),
                Derivation.Of(
                    DerivationOperator.Multiply,
                    Derivation.Reads(Region),
                    Derivation.Constant(Spread))),
            "opening");

    public static ulong Advance(ulong state, ulong seed)
    {
        return ExpressionEvaluation.Apply(Expression, Words(seed, (State, state)));
    }

    /// <summary>Returns the first state under which a region's instructions are read.</summary>
    public static ulong RegionKey(ulong seed, int region)
    {
        return ExpressionEvaluation.Apply(
            Opening,
            Words(seed, (MixingDescription.Step + "Seed", seed), (Region, (uint)region)));
    }

    private static Dictionary<string, ulong> Words(ulong seed, params (string Name, ulong Word)[] also)
    {
        var bound = new Dictionary<string, ulong>(StringComparer.Ordinal)
        {
            [MixingDescription.Step] = SeedWords.Step(seed),
            [MixingDescription.First] = SeedWords.First(seed),
            [MixingDescription.Second] = SeedWords.Second(seed)
        };

        foreach (var (name, word) in also) bound[name] = word;

        return bound;
    }
}
