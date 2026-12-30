using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Program;

/// <summary>Maps a position to the value a dispatch tests by a bijection chosen for one routine.</summary>
internal sealed class PositionDecoding
{
    private const int LeastFold = 13;

    private const ulong FoldSpan = 28;

    private readonly ulong _first;
    private readonly int _fold;
    private readonly ulong _second;
    private readonly ulong _bias;
    private readonly KeyWords? _keys;
    private readonly int _ordinal;
    private readonly ulong _firstMix;
    private readonly ulong _secondMix;
    private readonly ulong _biasMix;

    public PositionDecoding(WordStream words, KeyWords? keys)
    {
        _first = words.Next() | 1UL;
        _fold = LeastFold + (int)(words.Next() % FoldSpan);
        _second = words.Next() | 1UL;
        _bias = words.Next();
        _keys = keys;
        if (keys is null) return;

        _ordinal = (int)(words.Next() % KeyWords.Offered);
        _firstMix = words.Next();
        _secondMix = words.Next();
        _biasMix = words.Next();
        var key = keys.Meant(_ordinal);
        _first = (key ^ _firstMix) | 1UL;
        _second = unchecked(key * _secondMix) | 1UL;
        _bias = key ^ _biasMix;
    }

    public long Of(long position)
    {
        var word = unchecked((ulong)position * _first);
        word ^= word >> _fold;
        word = unchecked(word * _second);

        return unchecked((long)(word + _bias));
    }

    public MeaningValue Write(IEngineTarget target, MeaningValue word)
    {
        if (!word.Type.Accepts(WordMasks.Word) || word.Type.IsSigned)
            throw new EmissionException("A dispatch decodes an unsigned value of the engine's width but this one does "
                + "not.");

        var type = word.Type;
        var key = _keys?.Read(target, _ordinal);
        var scaled = target.Compute(MeaningEffect.Multiply, type, [word, First(target, type, key)]);

        var folded = target.Compute(
            MeaningEffect.Xor,
            type,
            [scaled, target.Compute(MeaningEffect.ShiftRight, type, [scaled, target.Constant(type, _fold)])]);

        var spread = target.Compute(MeaningEffect.Multiply, type, [folded, Second(target, type, key)]);

        return target.Compute(MeaningEffect.Add, type, [spread, Bias(target, type, key)]);
    }

    private MeaningValue First(IEngineTarget target, MeaningType type, MeaningValue? key)
    {
        if (key is null) return target.Constant(type, unchecked((long)_first));

        return WordMasks.Either(
            target,
            target.Compute(
                MeaningEffect.Xor,
                type,
                [key, target.Constant(type, unchecked((long)_firstMix))]),
            target.Constant(type, 1));
    }

    private MeaningValue Second(IEngineTarget target, MeaningType type, MeaningValue? key)
    {
        if (key is null) return target.Constant(type, unchecked((long)_second));

        return WordMasks.Either(
            target,
            target.Compute(
                MeaningEffect.Multiply,
                type,
                [key, target.Constant(type, unchecked((long)_secondMix))]),
            target.Constant(type, 1));
    }

    private MeaningValue Bias(IEngineTarget target, MeaningType type, MeaningValue? key)
    {
        if (key is null) return target.Constant(type, unchecked((long)_bias));

        return target.Compute(
            MeaningEffect.Xor,
            type,
            [key, target.Constant(type, unchecked((long)_biasMix))]);
    }
}
