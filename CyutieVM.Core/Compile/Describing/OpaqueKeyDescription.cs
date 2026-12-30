namespace CyutieVM.Core.Compile.Describing;

/// <summary>Describes the opaque key one type is known by.</summary>
internal static class OpaqueKeyDescription
{
    public const string TypeId = "typeId";

    public const string Seed = "seed";

    public const string Step = "step";

    public const string First = "first";

    public const string Second = "second";

    private const long Spread = unchecked((long)0xB360223973DB41E5UL);

    private const long Offset = unchecked((long)0xB350292AE0CE81DBUL);

    public static Derivation Expression { get; } =
        Derivation.Naming(
            "spread",
            Derivation.Of(
                DerivationOperator.Add,
                Derivation.Of(
                    DerivationOperator.Add,
                    Derivation.Of(
                        DerivationOperator.Multiply,
                        Derivation.Reads(Seed),
                        Derivation.Reads(Step)),
                    Derivation.Of(
                        DerivationOperator.Multiply,
                        Derivation.Reads(TypeId),
                        Derivation.Constant(Spread))),
                Derivation.Constant(Offset)),
            Derivation.Naming(
                "once",
                Derivation.Of(
                    DerivationOperator.Multiply,
                    XorFold("spread", 31),
                    Derivation.Reads(First)),
                Derivation.Naming(
                    "twice",
                    Derivation.Of(
                        DerivationOperator.Multiply,
                        XorFold("once", 29),
                        Derivation.Reads(Second)),
                    Derivation.Of(
                        DerivationOperator.Or,
                        XorFold("twice", 32),
                        Derivation.Constant(1)))));

    /// <summary>Computes the key of a type. It is always odd and cannot be mistaken for an absent one.</summary>
    public static long For(int typeId, ulong seed)
    {
        return unchecked((long)ExpressionEvaluation.Apply(
            Expression,
            new Dictionary<string, ulong>(StringComparer.Ordinal)
            {
                [TypeId] = unchecked((ulong)typeId),
                [Seed] = seed,
                [Step] = Vm.TinyVm.Key.Step(seed),
                [First] = Vm.TinyVm.Key.First(seed),
                [Second] = Vm.TinyVm.Key.Second(seed)
            }));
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
