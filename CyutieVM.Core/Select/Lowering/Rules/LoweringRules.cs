namespace CyutieVM.Core.Select.Lowering.Rules;

internal static class LoweringRules
{
    public static LoweringRuleRegistry Default { get; } = Build();

    /// <summary>Gets the rules a driver lowers through when it keeps instructions it cannot dissolve whole.</summary>
    public static LoweringRuleRegistry Stored { get; } = BuildStored();

    private static LoweringRuleRegistry Build()
    {
        return new LoweringRuleRegistry()
            .Register(new ArithmeticRule())
            .Register(new UnsignedArithmeticRule())
            .Register(new StackDuplicationRule())
            .Register(new CheckedArithmeticRule())
            .Register(new BitwiseRule())
            .Register(new ConstantRule())
            .Register(new ConversionRule())
            .Register(new LocalAccessRule())
            .Register(new FieldAccessRule())
            .Register(new ArrayAccessRule())
            .Register(new TypedElementAccessRule())
            .Register(new TypedIndirectAccessRule())
            .Register(new TypeTestRule())
            .Register(new SubViaComplementRule());
    }

    private static LoweringRuleRegistry BuildStored()
    {
        return new LoweringRuleRegistry()
            .Register(new ArithmeticRule())
            .Register(new UnsignedArithmeticRule())
            .Register(new StackDuplicationRule())
            .Register(new CheckedArithmeticRule())
            .Register(new BitwiseRule())
            .Register(new StoredLiteralRule())
            .Register(new ConstantRule())
            .Register(new ConversionRule())
            .Register(new LocalAccessRule())
            .Register(new StoredAccessRule())
            .Register(new StoredCallRule())
            .Register(new SubViaComplementRule());
    }
}
