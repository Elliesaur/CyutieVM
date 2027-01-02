using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Store;

namespace CyutieVM.Core.Generate.Providers.Activation;

/// <summary>
///     Draws a formula for each new record. It gives every value of the record its place. The record's own fields stay
///     in front because the heap reads them.
/// </summary>
internal sealed class TornLayout : IRecordLayout
{
    /// <summary>The most locations that stay free in front of a record.</summary>
    public const int WidestGap = 7;

    private const int OriginShift = 40;
    private const int GapShift = 61;

    /// <summary>The lower bits of a formula are the mask over the places the record has.</summary>
    private const int MaskBits = 16;

    private static readonly MeaningType Word = WordMasks.Word;

    private readonly IReadOnlyList<ApiMethod> _locations;
    private readonly ApiState _drawn;
    private readonly long _ownFields;
    private readonly long _widest;
    private readonly long _formulaAt;
    private readonly long _source;
    private readonly long _factor;
    private readonly long _step;

    public TornLayout(
        IEngineTarget target,
        IReadOnlyList<ApiMethod> locations,
        long ownFields,
        long widest,
        long formulaAt,
        long source,
        long factor,
        long step)
    {
        _locations = locations;
        _drawn = target.DeclareState("drawnFormula", Word);
        _ownFields = ownFields;
        _widest = widest;
        _formulaAt = formulaAt;
        _source = source;
        _factor = factor;
        _step = step;
    }

    public void WriteField(IEngineTarget target, ApiMethod field)
    {
        var (record, word) = target.Begin(field);
        var torn = target.Label();
        target.GoToWhen(WordMasks.AtMost(target, word, Constant(target, _ownFields - 1)), false, torn);
        target.Return(WordMasks.Sum(target, record, word));

        // An odd stride gives no two values one place.
        target.Mark(torn);
        var formula = target.Call(
                          _locations[StoreRoutines.Read],
                          [Class(target, LifetimeClass.Dynamic), FormulaOf(target, record)])
                      ?? throw new EmissionException("A formula is an integer and its location returned none.");
        var stride = WordMasks.Either(
            target, ShiftedRight(target, formula, MaskBits), Constant(target, 1));
        var value = target.Compute(MeaningEffect.Subtract, Word, [word, Constant(target, _ownFields)]);
        var place = WordMasks.Both(
            target,
            WordMasks.Sum(
                target,
                target.Compute(MeaningEffect.Multiply, Word, [value, stride]),
                ShiftedRight(target, formula, OriginShift)),
            WordMasks.Both(target, formula, Constant(target, (1L << MaskBits) - 1)));
        target.Return(
            WordMasks.Sum(target, WordMasks.Sum(target, record, Constant(target, _ownFields)), place));
        target.End();
    }

    public MeaningValue WriteStart(IEngineTarget target, MeaningValue end)
    {
        return WordMasks.Sum(target, end, ShiftedRight(target, target.Read(_drawn), GapShift));
    }

    public void WriteLayout(IEngineTarget target, MeaningValue record, MeaningValue size)
    {
        var mixed = target.Compute(MeaningEffect.Xor, Word, [target.Read(_drawn), WriteSource(target)]);
        var drawn = WordMasks.Sum(
            target,
            target.Compute(MeaningEffect.Multiply, Word, [mixed, Constant(target, _factor)]),
            Constant(target, _step));
        target.Write(_drawn, drawn);

        // What an activation points into lies behind its record and keeps its order.
        var fits = WordMasks.AtMost(target, size, Constant(target, _widest));
        var torn = WordMasks.Either(
            target,
            WordMasks.Both(target, size, fits),
            WordMasks.Both(target, Constant(target, _widest), WordMasks.Not(target, fits)));
        var mask = target.Compute(MeaningEffect.Subtract, Word, [torn, Constant(target, _ownFields + 1)]);
        var formula = WordMasks.Either(
            target, WordMasks.Both(target, drawn, Constant(target, -1L << MaskBits)), mask);
        target.Call(
            _locations[StoreRoutines.Write],
            [Class(target, LifetimeClass.Dynamic), FormulaOf(target, record), formula]);
    }

    // Each run draws the masks of the temporaries. What is stored and what it means differ by such a mask. A location
    // nothing has used stores zero. Its meaning still differs from run to run.
    private MeaningValue WriteSource(IEngineTarget target)
    {
        var at = Constant(target, _source);
        var stored = target.Call(
                         _locations[StoreRoutines.Read], [Class(target, LifetimeClass.Temporary), at])
                     ?? throw new EmissionException("A temporary is an integer and its location returned none.");
        var meant = Activations.Reading(_locations[StoreRoutines.Read], LifetimeClass.Temporary, at, target);

        return target.Compute(MeaningEffect.Xor, Word, [stored, meant]);
    }

    private MeaningValue FormulaOf(IEngineTarget target, MeaningValue record)
    {
        return WordMasks.Sum(target, record, Constant(target, _formulaAt));
    }

    private static MeaningValue Class(IEngineTarget target, LifetimeClass lifetime)
    {
        return Constant(target, StoredClasses.Ordinal(lifetime));
    }

    private static MeaningValue ShiftedRight(IEngineTarget target, MeaningValue value, long by)
    {
        return target.Compute(MeaningEffect.ShiftRight, Word, [value, Constant(target, by)]);
    }

    private static MeaningValue Constant(IEngineTarget target, long value)
    {
        return target.Constant(Word, value);
    }
}
