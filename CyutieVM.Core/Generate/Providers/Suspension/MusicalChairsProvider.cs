using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Suspension;

/// <summary>
///     Gives the values of each activation that stops another order in its record. Only the name of the suspension says
///     which value is where.
/// </summary>
internal sealed class MusicalChairsProvider : TicketedRecordProvider
{
    public const string Name = "musical-chairs";

    private const int StepAt = 32;
    private const int StartAt = 48;

    public override string Form => Name;

    protected override ulong Domain => 0x43_48_41_49_52_53_35_35UL;

    // An odd step reaches every place of a run whose length is a power of two exactly once.
    protected override MeaningValue WriteSeat(
        IEngineTarget target, MeaningValue name, MeaningValue field, long run, FormParameters parameters)
    {
        var ticket = TicketOf(target, name, parameters);
        var step = WordMasks.Either(
            target,
            target.Compute(MeaningEffect.ShiftRight, Word, [ticket, target.Constant(Word, StepAt)]),
            target.Constant(Word, 1));
        var start = target.Compute(MeaningEffect.ShiftRight, Word, [ticket, target.Constant(Word, StartAt)]);

        return WordMasks.Both(
            target,
            WordMasks.Sum(target, target.Compute(MeaningEffect.Multiply, Word, [field, step]), start),
            target.Constant(Word, run - 1));
    }
}
