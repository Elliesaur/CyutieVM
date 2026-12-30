using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Moves the first value of a pair to a new value chosen from itself and a fixed key word.</summary>
internal sealed class WordMix
{
    private readonly ulong _multiplier;
    private readonly int _shift;
    private readonly ulong _addend;

    private WordMix(int ordinal, Random draw)
    {
        Ordinal = ordinal;
        _multiplier = Word(draw) | 1;
        _shift = draw.Next(17, 48);
        _addend = Word(draw) | 0x0101_0000_0000_0001UL;
    }

    public int Ordinal { get; }

    public static WordMix Draw(int ordinal, Random draw)
    {
        return new WordMix(ordinal, draw);
    }

    public MeaningValue Write(IEngineTarget target, MeaningValue word, MeaningValue key)
    {
        var type = WordMasks.Word;
        var mixed = target.Compute(
            MeaningEffect.Multiply,
            type,
            [
                target.Compute(MeaningEffect.Xor, type, [word, key]),
                target.Constant(type, unchecked((long)_multiplier))
            ]);

        mixed = target.Compute(
            MeaningEffect.Xor,
            type,
            [mixed, target.Compute(MeaningEffect.ShiftRight, type, [mixed, target.Constant(type, _shift)])]);

        return target.Compute(MeaningEffect.Add, type, [mixed, target.Constant(type, unchecked((long)_addend))]);
    }

    private static ulong Word(Random draw)
    {
        return (ulong)draw.NextInt64() ^ ((ulong)draw.NextInt64() << 1);
    }
}
