using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>
///     The locals read by a body's value encodings: two key values, a multiplier and the multiplier's inverse.
/// </summary>
internal sealed class EncodingKeys
{
    private const int Rounds = 5;

    public EncodingKeys(
        CilLocalVariable first, CilLocalVariable second, CilLocalVariable multiplier, CilLocalVariable inverse)
    {
        First = first;
        Second = second;
        Multiplier = multiplier;
        Inverse = inverse;
    }

    /// <summary>Gets the local that stores the first key value. Its odd form is the multiplier.</summary>
    public CilLocalVariable First { get; }

    public CilLocalVariable Second { get; }

    public CilLocalVariable Multiplier { get; }

    public CilLocalVariable Inverse { get; }

    /// <summary>Creates keys over locals that belong to no body and that a proof reads and writes.</summary>
    public static EncodingKeys Standalone(ModuleDefinition module)
    {
        return new EncodingKeys(Local(module), Local(module), Local(module), Local(module));
    }

    public List<CilInstruction> Opening()
    {
        return Opening(First, Multiplier, Inverse, Inverse);
    }

    public static List<CilInstruction> Opening(
        CilLocalVariable word, CilLocalVariable multiplier, CilLocalVariable inverse, CilLocalVariable steps)
    {
        List<CilInstruction> code =
        [
            new(CilOpCodes.Ldloc, word),
            new(CilOpCodes.Ldc_I8, 1L),
            new(CilOpCodes.Or),
            new(CilOpCodes.Stloc, multiplier),
            new(CilOpCodes.Ldloc, multiplier),
            new(CilOpCodes.Stloc, steps)
        ];

        for (var round = 0; round < Rounds; round++)
        {
            code.Add(new CilInstruction(CilOpCodes.Ldloc, steps));
            code.Add(new CilInstruction(CilOpCodes.Ldc_I8, 2L));
            code.Add(new CilInstruction(CilOpCodes.Ldloc, multiplier));
            code.Add(new CilInstruction(CilOpCodes.Ldloc, steps));
            code.Add(new CilInstruction(CilOpCodes.Mul));
            code.Add(new CilInstruction(CilOpCodes.Sub));
            code.Add(new CilInstruction(CilOpCodes.Mul));
            code.Add(new CilInstruction(CilOpCodes.Stloc, steps));
        }

        code.Add(new CilInstruction(CilOpCodes.Ldloc, steps));
        code.Add(new CilInstruction(CilOpCodes.Stloc, inverse));

        return code;
    }

    private static CilLocalVariable Local(ModuleDefinition module)
    {
        return new CilLocalVariable(module.CorLibTypeFactory.Int64);
    }
}
