namespace CyutieVM.Core.Compile.Describing;

/// <summary>Describes the two rounds through which a value is mixed.</summary>
internal static class MixingDescription
{
    public const string Step = "step";

    public const string First = "first";

    public const string Second = "second";

    /// <summary>Describes one mixed value. The prefix keeps the round names of two mixers apart.</summary>
    public static Derivation Of(Derivation word, string under)
    {
        return Derivation.Naming(
            under + "strided",
            Derivation.Of(DerivationOperator.Add, word, Derivation.Reads(Step)),
            Derivation.Naming(
                under + "once",
                Derivation.Of(
                    DerivationOperator.Multiply,
                    XorFold(under + "strided", 32),
                    Derivation.Reads(First)),
                Derivation.Naming(
                    under + "twice",
                    Derivation.Of(
                        DerivationOperator.Multiply,
                        XorFold(under + "once", 29),
                        Derivation.Reads(Second)),
                    XorFold(under + "twice", 32))));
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
