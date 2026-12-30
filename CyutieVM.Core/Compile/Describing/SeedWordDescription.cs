namespace CyutieVM.Core.Compile.Describing;

/// <summary>Describes one of the values chosen from a seed.</summary>
internal static class SeedWordDescription
{
    public const string Seed = "seed";

    public const string Which = "which";

    private const int Lift = 40;

    public static Derivation Expression { get; } =
        Derivation.Naming(
            "multiplier",
            Odd(
                Derivation.Of(
                    DerivationOperator.Xor,
                    Derivation.Reads(Seed),
                    Derivation.Of(
                        DerivationOperator.ShiftLeft,
                        Derivation.Of(
                            DerivationOperator.Add,
                            Derivation.Reads(Which),
                            Derivation.Constant(1)),
                        Derivation.Constant(Lift)))),
            Derivation.Naming(
                "strided",
                Derivation.Of(
                    DerivationOperator.Add,
                    Derivation.Reads(Seed),
                    Derivation.Of(
                        DerivationOperator.Multiply,
                        Derivation.Reads(Which),
                        Derivation.Reads("multiplier"))),
                Derivation.Naming(
                    "mixed",
                    Derivation.Of(
                        DerivationOperator.Multiply,
                        XorFold("strided", 31),
                        Derivation.Reads("multiplier")),
                    Odd(XorFold("mixed", 29)))));

    /// <summary>Computes one chosen value. It is always odd.</summary>
    public static ulong For(ulong seed, int which)
    {
        return ExpressionEvaluation.Apply(
            Expression,
            new Dictionary<string, ulong>(StringComparer.Ordinal)
            {
                [Seed] = seed,
                [Which] = unchecked((ulong)which)
            });
    }

    private static Derivation Odd(Derivation word)
    {
        return Derivation.Of(DerivationOperator.Or, word, Derivation.Constant(1));
    }

    private static Derivation XorFold(string name, int shift)
    {
        return Derivation.Of(
            DerivationOperator.Xor,
            Derivation.Reads(name),
            Derivation.Of(
                DerivationOperator.ShiftRightUnsigned,
                Derivation.Reads(name),
                Derivation.Constant(shift)));
    }
}
