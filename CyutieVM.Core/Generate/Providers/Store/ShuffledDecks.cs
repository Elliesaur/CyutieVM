using System.Numerics;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Store;

/// <summary>
///     Keeps temporaries in two decks of cells. A formula drawn at run time deals each of them its place. Every access
///     moves one temporary to the new deck and the next deal is drawn once the old deck is empty.
/// </summary>
internal sealed class ShuffledDecks : ITemporaryWords
{
    private const int LeastCards = 16;

    private const long StrideShift = 40;
    private const long OriginShift = 20;

    private static readonly MeaningType Word = WordMasks.Word;

    private readonly TemporaryCoats _coats;
    private readonly ApiState _cells;
    private readonly ApiState _next;
    private readonly ApiState _oldDeck;
    private readonly ApiState _drawn;
    private readonly ApiState _run;
    private readonly Deal _old;
    private readonly Deal _new;
    private readonly ApiMethod _moves;
    private readonly ApiMethod _takes;
    private readonly ApiMethod _puts;
    private readonly long _cards;
    private readonly long _factor;
    private readonly long _step;
    private readonly long _keyFactor;

    public ShuffledDecks(
        IEngineTarget target, EngineBuild build, int temporaries, long factor, long step, long keyFactor)
    {
        _cards = Math.Max(LeastCards, (long)BitOperations.RoundUpToPowerOf2((uint)temporaries));
        _factor = factor;
        _step = step;
        _keyFactor = keyFactor;
        _cells = target.DeclareExtent("decks", Word, (int)(2 * _cards));
        _coats = TemporaryCoats.Over(target, build, [_cells]);
        _next = target.DeclareState("nextToMove", Word);
        _oldDeck = target.DeclareState("oldDeck", Word);
        _drawn = target.DeclareState("drawnDeal", Word);
        _run = build.ApiOf(Requirement.Masking).StateFor(MaskingSites.DerivedRunCapability);
        _old = Deal.Declare(target, "old");
        _new = Deal.Declare(target, "new");
        _moves = target.DeclareRoutine("movesOne", null, []);
        _takes = target.DeclareRoutine("takesFromADeck", Word, [Word]);
        _puts = target.DeclareRoutine("putsInADeck", null, [Word, Word]);
        WriteMoves(target);
        WriteTakes(target);
        WritePuts(target);
    }

    /// <summary>The formula that gives each temporary its place in one deck and the key it has there.</summary>
    private readonly record struct Deal(ApiState Stride, ApiState Origin, ApiState Key)
    {
        public static Deal Declare(IEngineTarget target, string name)
        {
            return new Deal(
                target.DeclareState(name + "Stride", Word),
                target.DeclareState(name + "Origin", Word),
                target.DeclareState(name + "Key", Word));
        }
    }

    public void WriteRead(IEngineTarget target, MeaningValue position, long from, long to)
    {
        target.Return(
            target.Call(_takes, [position])
            ?? throw new EmissionException("A temporary is an integer and its routine returned none."));
    }

    public void WriteWrite(IEngineTarget target, MeaningValue position, MeaningValue word, long from, long to)
    {
        target.Call(_puts, [position, word]);
        target.Return(null);
    }

    private void WriteMoves(IEngineTarget target)
    {
        target.Begin(_moves);
        var card = target.Read(_next);
        var dealt = target.Label();
        target.GoToWhen(WordMasks.AnyBitSet(target, card), true, dealt);
        WriteDeal(target);

        target.Mark(dealt);
        var word = ReadFrom(target, _old, card, false);
        WriteTo(target, _new, card, word, true);

        // What the program keeps steers the deals that follow.
        target.Write(_drawn, WordMasks.Sum(target, target.Read(_drawn), word));

        var after = WordMasks.Sum(target, card, target.Constant(Word, 1));
        var stays = target.Label();
        target.GoToWhen(WordMasks.Same(target, after, target.Constant(Word, _cards)), false, stays);
        target.Write(_oldDeck, Xored(target, target.Read(_oldDeck), target.Constant(Word, _cards)));
        target.Write(_old.Stride, target.Read(_new.Stride));
        target.Write(_old.Origin, target.Read(_new.Origin));
        target.Write(_old.Key, target.Read(_new.Key));
        target.Write(_next, target.Constant(Word, 0));
        target.Return(null);

        target.Mark(stays);
        target.Write(_next, after);
        target.Return(null);
        target.End();
    }

    private void WriteDeal(IEngineTarget target)
    {
        var mixed = Xored(target, target.Read(_drawn), target.Read(_run, target.Constant(Word, 0)));
        var drawn = WordMasks.Sum(
            target,
            target.Compute(MeaningEffect.Multiply, Word, [mixed, target.Constant(Word, _factor)]),
            target.Constant(Word, _step));
        target.Write(_drawn, drawn);
        target.Write(_new.Stride, ShiftedRight(target, drawn, StrideShift));
        target.Write(_new.Origin, ShiftedRight(target, drawn, OriginShift));
        target.Write(
            _new.Key, target.Compute(MeaningEffect.Multiply, Word, [drawn, target.Constant(Word, _keyFactor)]));
    }

    private void WriteTakes(IEngineTarget target)
    {
        var card = target.Begin(_takes)[0];
        target.Call(_moves, []);
        var waits = target.Label();
        target.GoToWhen(target.Compare(MeaningRelation.Less, card, target.Read(_next)), false, waits);
        target.Return(ReadFrom(target, _new, card, true));
        target.Mark(waits);
        target.Return(ReadFrom(target, _old, card, false));
        target.End();
    }

    private void WritePuts(IEngineTarget target)
    {
        var (card, word) = target.Begin(_puts);
        target.Call(_moves, []);
        var waits = target.Label();
        target.GoToWhen(target.Compare(MeaningRelation.Less, card, target.Read(_next)), false, waits);
        WriteTo(target, _new, card, word, true);
        target.Return(null);
        target.Mark(waits);
        WriteTo(target, _old, card, word, false);
        target.Return(null);
        target.End();
    }

    private MeaningValue ReadFrom(IEngineTarget target, Deal deal, MeaningValue card, bool inNewDeck)
    {
        var stored = _coats.Read(target, _cells, Place(target, deal, card, inNewDeck));

        return Xored(target, stored, Key(target, deal, card));
    }

    private void WriteTo(IEngineTarget target, Deal deal, MeaningValue card, MeaningValue word, bool inNewDeck)
    {
        _coats.Write(
            target, _cells, Xored(target, word, Key(target, deal, card)), Place(target, deal, card, inNewDeck));
    }

    // An odd stride gives no two cards one place. The first deck is laid out before any deal and its stride is zero.
    private MeaningValue Place(IEngineTarget target, Deal deal, MeaningValue card, bool inNewDeck)
    {
        var stride = WordMasks.Either(target, target.Read(deal.Stride), target.Constant(Word, 1));
        var stepped = target.Compute(MeaningEffect.Multiply, Word, [card, stride]);
        var place = WordMasks.Both(
            target,
            WordMasks.Sum(target, stepped, target.Read(deal.Origin)),
            target.Constant(Word, _cards - 1));
        var deck = target.Read(_oldDeck);
        if (inNewDeck) deck = Xored(target, deck, target.Constant(Word, _cards));

        return Xored(target, place, deck);
    }

    private MeaningValue Key(IEngineTarget target, Deal deal, MeaningValue card)
    {
        return WordMasks.Sum(
            target,
            target.Read(deal.Key),
            target.Compute(MeaningEffect.Multiply, Word, [card, target.Constant(Word, _keyFactor)]));
    }

    private static MeaningValue Xored(IEngineTarget target, MeaningValue left, MeaningValue right)
    {
        return target.Compute(MeaningEffect.Xor, Word, [left, right]);
    }

    private static MeaningValue ShiftedRight(IEngineTarget target, MeaningValue value, long by)
    {
        return target.Compute(MeaningEffect.ShiftRight, Word, [value, target.Constant(Word, by)]);
    }
}
