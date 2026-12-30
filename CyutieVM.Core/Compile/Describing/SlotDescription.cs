namespace CyutieVM.Core.Compile.Describing;

/// <summary>Describes which permutation an instruction at one position is read through.</summary>
internal static class SlotDescription
{
    public const string First = "first";

    public const string Second = "second";

    public const string Step = "step";

    /// <summary>The name of the input the variant index is spread by.</summary>
    public const string VariantWord = "variantWord";

    public const string Region = "region";

    public const string Variant = "variant";

    /// <summary>The name of the input for the instruction's offset within its region.</summary>
    public const string Offset = "offset";

    private const int RegionShift = 23;

    /// <summary>Gets the derivation before the table count narrows it.</summary>
    public static Derivation Expression { get; } =
        Derivation.Naming(
            "sum",
            Derivation.Of(
                DerivationOperator.Add,
                Derivation.Of(
                    DerivationOperator.Add,
                    Derivation.Of(
                        DerivationOperator.Add,
                        Derivation.Reads(First),
                        Derivation.Of(
                            DerivationOperator.ShiftLeft,
                            Derivation.Reads(Region),
                            Derivation.Constant(RegionShift))),
                    Derivation.Of(
                        DerivationOperator.Multiply,
                        Derivation.Reads(Variant),
                        Derivation.Reads(VariantWord))),
                Derivation.Of(
                    DerivationOperator.Multiply,
                    Derivation.Reads(Offset),
                    Derivation.Reads(Step))),
            MixingDescription.Of(Derivation.Reads("sum"), "slot"));

    /// <summary>Returns which table an instruction is read through. The table count must be a power of two.</summary>
    public static int For(ulong seed, int region, int variant, int offset, int tables)
    {
        if (tables <= 0 || (tables & (tables - 1)) != 0)
            throw new ArgumentOutOfRangeException(
                nameof(tables), tables,
                "The table count must be a power of two because it narrows the mixed word by masking.");

        var mixed = ExpressionEvaluation.Apply(
            Expression,
            new Dictionary<string, ulong>(StringComparer.Ordinal)
            {
                [First] = SeedWords.First(seed),
                [Second] = SeedWords.Second(seed),
                [Step] = SeedWords.Step(seed),
                [VariantWord] = SeedWordDescription.For(seed, 0),
                [Region] = (uint)region,
                [Variant] = (uint)variant,
                [Offset] = (uint)offset
            });

        return (int)(mixed & (ulong)(tables - 1));
    }
}
