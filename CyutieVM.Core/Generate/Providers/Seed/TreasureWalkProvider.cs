using System.Collections.Concurrent;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Seed;

/// <summary>
///     Spreads the seed over a table and forgets it. A word is what a walk through the table gathers. Each place says
///     where the walk goes next.
/// </summary>
internal sealed class TreasureWalkProvider : FoldedSeedProvider
{
    public const string Name = "treasure-walk";

    private const int PlaceBits = 8;
    private const int Places = 1 << PlaceBits;
    private const int Steps = 6;
    private const int Bits = 64;

    /// <summary>How many seeds keep their table while programs are built.</summary>
    private const int MostTables = 64;

    private static readonly ConcurrentDictionary<(ulong Seed, FormParameters Parameters), ulong[]> Tables = [];

    public override string Form => Name;

    protected override ulong Domain => 0x54_52_45_41_53_55_52_45UL;

    public override ulong DeriveWord(ulong seed, ulong domain, int ordinal, FormParameters parameters)
    {
        AssertOrdinal(ordinal);
        var mixer = new WordMixer(parameters);
        var table = TableOf(seed, parameters, mixer);
        var gathered = mixer.Mix(domain, (ulong)ordinal);
        for (var step = 0; step < Steps; step++)
            gathered = mixer.Mix(table[gathered >> (Bits - PlaceBits)], gathered);

        return gathered;
    }

    protected override FormParameters Extended(FormParameters parameters, WordStream words)
    {
        return WordMixer.Choose(parameters, words);
    }

    protected override IKeptSecret DeclareSecret(IEngineTarget target, FormParameters parameters)
    {
        return new SpreadSeed(target, parameters);
    }

    private static ulong[] TableOf(ulong seed, FormParameters parameters, WordMixer mixer)
    {
        if (Tables.Count > MostTables) Tables.Clear();

        return Tables.GetOrAdd(
            (seed, parameters),
            _ => [.. Enumerable.Range(0, Places).Select(place => mixer.Mix(seed, (ulong)place + 1))]);
    }

    private sealed class SpreadSeed : IKeptSecret
    {
        private readonly WordMixer _mixer;
        private readonly ApiState _table;
        private readonly ApiState _run;
        private readonly ApiState _filled;
        private readonly ApiMethod _gathers;

        public SpreadSeed(IEngineTarget target, FormParameters parameters)
        {
            _mixer = new WordMixer(parameters);
            _table = target.DeclareExtent("treasureTable", Word, Places);
            _run = target.DeclareState("treasureRun", Word);
            _filled = target.DeclareState("treasureFilled", Word);
            _gathers = target.DeclareRoutine("gathersAPlace", Word, [Word]);
            WriteGathers(target);
        }

        public void WriteKept(IEngineTarget target, MeaningValue seed)
        {
            // The place of the stack differs from run to run. It decides where the places are and how they are masked.
            target.Write(_run, _mixer.WriteMix(target, target.FrameWord(), seed));
            target.Write(_filled, target.Constant(Word, 0));
            var next = target.Label();
            target.Mark(next);
            var place = target.Read(_filled);
            var after = WordMasks.Sum(target, place, target.Constant(Word, 1));
            var word = _mixer.WriteMix(target, seed, after);
            target.Write(
                _table, target.Compute(MeaningEffect.Xor, Word, [word, Mask(target, place)]), Moved(target, place));
            target.Write(_filled, after);
            target.GoToWhen(
                target.Compare(MeaningRelation.Less, after, target.Constant(Word, Places)), true, next);
        }

        public MeaningValue WriteWord(IEngineTarget target, MeaningValue domain, MeaningValue ordinal)
        {
            var gathered = _mixer.WriteMix(target, domain, ordinal);
            for (var step = 0; step < Steps; step++)
                gathered = target.Call(_gathers, [gathered])
                           ?? throw new EmissionException("A walk gathers integers and this step returned none.");

            return gathered;
        }

        private void WriteGathers(IEngineTarget target)
        {
            var gathered = target.Begin(_gathers)[0];
            var place = target.Compute(
                MeaningEffect.ShiftRight, Word, [gathered, target.Constant(Word, Bits - PlaceBits)]);
            var held = target.Read(_table, Moved(target, place));
            target.Return(
                _mixer.WriteMix(
                    target, target.Compute(MeaningEffect.Xor, Word, [held, Mask(target, place)]), gathered));
            target.End();
        }

        private MeaningValue Mask(IEngineTarget target, MeaningValue place)
        {
            return _mixer.WriteMix(target, target.Read(_run), place);
        }

        private MeaningValue Moved(IEngineTarget target, MeaningValue place)
        {
            return target.Compute(
                MeaningEffect.Xor,
                Word,
                [place, WordMasks.Both(target, target.Read(_run), target.Constant(Word, Places - 1))]);
        }
    }
}
