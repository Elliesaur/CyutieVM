using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers;

/// <summary>Mixes two words into one. The build and the engine get the same result.</summary>
internal sealed class WordMixer
{
    private const string First = "mixer-first";
    private const string Second = "mixer-second";
    private const string Third = "mixer-third";

    private const int FirstShift = 29;
    private const int SecondShift = 32;

    private static readonly MeaningType Word = WordMasks.Word;

    private readonly ulong _first;
    private readonly ulong _second;
    private readonly ulong _third;

    public WordMixer(FormParameters parameters)
    {
        _first = (ulong)parameters.Number(First);
        _second = (ulong)parameters.Number(Second);
        _third = (ulong)parameters.Number(Third);
    }

    public static FormParameters Choose(FormParameters parameters, WordStream words)
    {
        return parameters
            .WithNumber(First, (long)(words.Next() | 1UL))
            .WithNumber(Second, (long)(words.Next() | 1UL))
            .WithNumber(Third, (long)(words.Next() | 1UL));
    }

    public ulong Mix(ulong left, ulong right)
    {
        var mixed = unchecked((left ^ (right * _first)) * _second);
        mixed ^= mixed >> FirstShift;
        mixed = unchecked(mixed * _third);

        return mixed ^ (mixed >> SecondShift);
    }

    public MeaningValue WriteMix(IEngineTarget target, MeaningValue left, MeaningValue right)
    {
        var joined = target.Compute(MeaningEffect.Xor, Word, [left, Times(target, right, _first)]);
        var mixed = Shifted(target, Times(target, joined, _second), FirstShift);

        return Shifted(target, Times(target, mixed, _third), SecondShift);
    }

    /// <summary>Adds the instructions that replace the two words on the stack with their mix.</summary>
    public void AddMix(CilInstructionCollection code)
    {
        AddTimes(code, _first);
        code.Add(CilOpCodes.Xor);
        AddTimes(code, _second);
        AddShifted(code, FirstShift);
        AddTimes(code, _third);
        AddShifted(code, SecondShift);
    }

    private static void AddTimes(CilInstructionCollection code, ulong factor)
    {
        code.Add(CilOpCodes.Ldc_I8, (long)factor);
        code.Add(CilOpCodes.Mul);
    }

    private static void AddShifted(CilInstructionCollection code, int by)
    {
        code.Add(CilOpCodes.Dup);
        code.Add(CilOpCodes.Ldc_I4, by);
        code.Add(CilOpCodes.Shr_Un);
        code.Add(CilOpCodes.Xor);
    }

    private static MeaningValue Times(IEngineTarget target, MeaningValue value, ulong factor)
    {
        return target.Compute(MeaningEffect.Multiply, Word, [value, target.Constant(Word, (long)factor)]);
    }

    private static MeaningValue Shifted(IEngineTarget target, MeaningValue value, int by)
    {
        return target.Compute(
            MeaningEffect.Xor,
            Word,
            [value, target.Compute(MeaningEffect.ShiftRight, Word, [value, target.Constant(Word, by)])]);
    }
}
