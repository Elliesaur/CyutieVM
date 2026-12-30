using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Compile.Describing;

namespace CyutieVM.Core.Compile.Builder;

/// <summary>Emits the mask of the cell at an address.</summary>
internal static class CellMaskEmission
{
    public const string Key = "key";

    public const string Address = "address";

    public const string Step = "step";

    public const string First = "first";

    private const int FirstShift = 29;

    private const int SecondShift = 32;

    public static Derivation For(ulong seed)
    {
        return DerivationForms.Choose(Expression, seed);
    }

    public static Derivation Expression { get; } =
        Derivation.Naming(
            "strided",
            Derivation.Of(
                DerivationOperator.Add,
                Derivation.Reads(Key),
                Derivation.Of(
                    DerivationOperator.Multiply,
                    Derivation.Reads(Address),
                    Derivation.Reads(Step))),
            Derivation.Naming(
                "mixed",
                Derivation.Of(
                    DerivationOperator.Multiply,
                    XorFold("strided", FirstShift),
                    Derivation.Reads(First)),
                XorFold("mixed", SecondShift)));

    /// <summary>Emits the mask and leaves it on the stack as a 64 bit word.</summary>
    public static void Emit(
        CilInstructionCollection il,
        CilMethodBody body,
        TypeSignature word,
        ulong seed,
        Action pushKey,
        Action pushAddress,
        Action pushStep,
        Action pushFirst)
    {
        ExpressionEmission.Emit(il, body, word, For(seed), new Dictionary<string, Action>(StringComparer.Ordinal)
        {
            [Key] = pushKey,
            [Address] = pushAddress,
            [Step] = pushStep,
            [First] = pushFirst
        });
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
