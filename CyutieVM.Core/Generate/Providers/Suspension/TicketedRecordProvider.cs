using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Suspension;

/// <summary>
///     Draws a number for each activation that stops. The upper half of it is in the name of the suspension. No two
///     suspensions have the same name even when they use the same record.
/// </summary>
internal abstract class TicketedRecordProvider : DynamicRecordProvider
{
    private const string TicketRun = "suspensionTickets";

    protected override FormParameters Ticketed(
        FormParameters parameters, FormDescription chosenSoFar, WordStream words)
    {
        var highest = parameters.Number(DynamicOrigin) + parameters.Number(RecordsFrom)
                      + (parameters.Number(RecordRoom) * parameters.Number(Suspensions.RecordWidth));
        if (highest > LowHalf)
            throw new FormCompositionException(
                $"The Suspension form '{Form}' places records up to {highest}. A name has half a word for that.");

        return WordMixer.Choose(parameters, words);
    }

    protected override void DeclareTickets(IEngineTarget target, FormParameters parameters)
    {
        target.DeclareClaimedRun(TicketRun, Word, (int)parameters.Number(RecordRoom));
    }

    // The place of the stack differs from run to run.
    protected override MeaningValue WriteTicket(IEngineTarget target, MeaningValue record, FormParameters parameters)
    {
        var tickets = TicketsOf(target);
        var at = Numbered(target, record, parameters);
        var drawn = new WordMixer(parameters).WriteMix(target, target.Read(tickets, at), target.FrameWord());
        target.Write(tickets, drawn, at);
        var half = target.Constant(Word, Half);

        return WordMasks.Either(
            target,
            target.Compute(
                MeaningEffect.ShiftLeft,
                Word,
                [target.Compute(MeaningEffect.ShiftRight, Word, [drawn, half]), half]),
            record);
    }

    protected override MeaningValue WriteRecordOf(IEngineTarget target, MeaningValue ticket)
    {
        return WordMasks.Both(target, ticket, target.Constant(Word, LowHalf));
    }

    protected static ApiState TicketsOf(IEngineTarget target)
    {
        return target.States.FirstOrDefault(state => string.Equals(state.Name, TicketRun, StringComparison.Ordinal))
               ?? throw new EmissionException("The Suspension form declares no run for the numbers it draws.");
    }
}
