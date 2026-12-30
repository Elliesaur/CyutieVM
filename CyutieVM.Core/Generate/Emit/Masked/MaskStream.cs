using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit.Masked;

/// <summary>
///     Writes the masks for arithmetic. They depend on part of every value computed with and runs that differ in one
///     value get different masks from there on.
/// </summary>
internal sealed class MaskStream
{
    private const string HistoryLocation = "maskHistory";

    private const int Shift = 31;

    /// <summary>One mask in this many is computed twice to limit the cost.</summary>
    private const int TwiceOneIn = 4;

    private readonly IEngineTarget _target;
    private readonly ApiState _history;
    private readonly ulong _seed;
    private readonly Dictionary<MeaningValue, (MeaningValue Word, ulong Factor)> _made = [];
    private MeaningValue? _word;
    private int _drawn;

    public MaskStream(IEngineTarget target, ulong seed)
    {
        _target = target;
        _seed = seed;
        _history = target.DeclareState(HistoryLocation, WordMasks.Word);
    }

    /// <summary>Starts the masks of one operation from the masked half of a value it reads.</summary>
    public void Start(MeaningValue masked)
    {
        _made.Clear();
        var before = _target.Read(_history);
        _word = Mix(_target.Compute(MeaningEffect.Xor, WordMasks.Word, [before, masked]), Factor());
        _target.Write(_history, _word);
    }

    public MeaningValue Next()
    {
        var word = _word ?? throw new EmissionException("No operation has started the masks it draws.");
        var factor = Factor();
        var mask = Mix(word, factor);
        _made[mask] = (word, factor);

        return mask;
    }

    /// <summary>
    ///     Returns a mask for its second use. Some are computed another way. The two agree only when every number in
    ///     both is the one the build wrote.
    /// </summary>
    public MeaningValue Again(MeaningValue mask)
    {
        if (!_made.TryGetValue(mask, out var made) || SeededRandom.Hash(_seed, $"twice/{_drawn++}") % TwiceOneIn != 0)
            return mask;

        var part = SeededRandom.Hash(_seed, $"part/{_drawn++}");

        return Fold(_target.Compute(
            MeaningEffect.Add,
            WordMasks.Word,
            [Multiply(made.Word, part), Multiply(made.Word, unchecked(made.Factor - part))]));
    }

    public ulong DrawFixed()
    {
        return SeededRandom.Hash(_seed, $"fixed/{_drawn++}");
    }

    private ulong Factor()
    {
        return SeededRandom.Hash(_seed, $"mask/{_drawn++}") | 1UL;
    }

    private MeaningValue Mix(MeaningValue word, ulong factor)
    {
        return Fold(Multiply(word, factor));
    }

    private MeaningValue Multiply(MeaningValue word, ulong factor)
    {
        return _target.Compute(
            MeaningEffect.Multiply, WordMasks.Word, [word, _target.Constant(WordMasks.Word, unchecked((long)factor))]);
    }

    private MeaningValue Fold(MeaningValue spread)
    {
        return _target.Compute(
            MeaningEffect.Xor,
            WordMasks.Word,
            [
                spread,
                _target.Compute(
                    MeaningEffect.ShiftRight, WordMasks.Word, [spread, _target.Constant(WordMasks.Word, Shift)])
            ]);
    }
}
