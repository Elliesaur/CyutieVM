using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>An invertible function of a 64-bit value chosen once per build from cheap steps.</summary>
internal sealed class Correlation
{
    private const int Steps = 4;

    private const int Kinds = 4;

    private readonly (int Kind, ulong Operand)[] _steps = new (int, ulong)[Steps];

    private Correlation(Random draw)
    {
        for (var at = 0; at < Steps; at++)
        {
            var kind = draw.Next(Kinds);
            var operand = kind switch
            {
                3 => (ulong)draw.Next(1, 64),
                1 => Word(draw) | 1,
                _ => Word(draw) | 0x0101_0000_0000_0001UL
            };

            _steps[at] = (kind, operand);
        }
    }

    public static Correlation Draw(Random draw)
    {
        return new Correlation(draw);
    }

    /// <summary>Returns the second value of a pair whose first value is given.</summary>
    public ulong Apply(ulong word)
    {
        foreach (var (kind, operand) in _steps)
            word = kind switch
            {
                0 => unchecked(word + operand),
                1 => unchecked(word * operand),
                2 => word ^ operand,
                _ => word ^ (word >> (int)operand)
            };

        return word;
    }

    /// <summary>Writes the steps over a value the engine has and returns the image.</summary>
    public MeaningValue Apply(IEngineTarget target, MeaningValue word)
    {
        var type = WordMasks.Word;
        foreach (var (kind, operand) in _steps)
        {
            if (kind == 3)
            {
                word = target.Compute(
                    MeaningEffect.Xor,
                    type,
                    [word, target.Compute(MeaningEffect.ShiftRight, type, [word, target.Constant(type, (long)operand)])]);

                continue;
            }

            word = target.Compute(
                kind switch
                {
                    0 => MeaningEffect.Add,
                    1 => MeaningEffect.Multiply,
                    _ => MeaningEffect.Xor
                },
                type,
                [word, target.Constant(type, unchecked((long)operand))]);
        }

        return word;
    }

    /// <summary>Writes the instructions that replace a 64-bit value on the stack with its image.</summary>
    public void Write(List<CilInstruction> code)
    {
        foreach (var (kind, operand) in _steps)
        {
            if (kind == 3)
            {
                code.Add(new CilInstruction(CilOpCodes.Dup));
                code.Add(new CilInstruction(CilOpCodes.Ldc_I4, (int)operand));
                code.Add(new CilInstruction(CilOpCodes.Shr_Un));
                code.Add(new CilInstruction(CilOpCodes.Xor));

                continue;
            }

            code.Add(new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)operand)));
            code.Add(new CilInstruction(kind switch
            {
                0 => CilOpCodes.Add,
                1 => CilOpCodes.Mul,
                _ => CilOpCodes.Xor
            }));
        }
    }

    private static ulong Word(Random draw)
    {
        return (ulong)draw.NextInt64() ^ ((ulong)draw.NextInt64() << 1);
    }
}
