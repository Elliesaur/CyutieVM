using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Suspension;

/// <summary>
///     Seals every word an activation leaves behind when it stops. The seal is made from the number drawn for that stop
///     and the position of the word.
/// </summary>
internal sealed class SealedLetterProvider : TicketedRecordProvider
{
    public const string Name = "sealed-letter";

    private const string FirstRecord = "first-record";

    private const string OpensRoutine = "suspensionOpensALetter";

    public override string Form => Name;

    protected override ulong Domain => 0x53_45_41_4C_45_44_4C_54UL;

    public override ApiMethod OpensOf(IEngineTarget target)
    {
        return target.Routines.FirstOrDefault(
                   routine => string.Equals(routine.Name, OpensRoutine, StringComparison.Ordinal))
               ?? throw new EmissionException($"The Suspension form '{Name}' declares no routine that opens a word.");
    }

    // A grant that allocates from its end leaves the part that no record fits in at its start.
    protected override FormParameters Ticketed(
        FormParameters parameters, FormDescription chosenSoFar, WordStream words)
    {
        var extent = Suspensions.ExtentOf(chosenSoFar);
        var granted = extent.Granted(chosenSoFar.Of(Requirement.ExtentAndLifetime).Parameters);
        var left = extent.GrantsDownward ? granted % parameters.Number(Suspensions.RecordWidth) : 0;

        return base.Ticketed(parameters, chosenSoFar, words)
            .WithNumber(FirstRecord, parameters.Number(RecordsFrom) + left);
    }

    protected override void DeclareTickets(IEngineTarget target, FormParameters parameters)
    {
        base.DeclareTickets(target, parameters);
        WriteOpening(target, target.DeclareRoutine(OpensRoutine, Word, [Word, Word]), parameters);
    }

    protected override MeaningValue WriteSeal(IEngineTarget target, MeaningValue position, FormParameters parameters)
    {
        return SealAt(target, position, WriteNumber(target, position, parameters), parameters);
    }

    // A collection reads more than the records. What is not in one of them is not sealed.
    private static void WriteOpening(IEngineTarget target, ApiMethod opens, FormParameters parameters)
    {
        var (position, word) = target.Begin(opens);
        var open = target.Label();
        var number = WriteNumber(target, position, parameters);
        target.GoToWhen(
            WordMasks.AtMost(target, target.Constant(Word, parameters.Number(RecordRoom)), number), true, open);
        target.Return(
            target.Compute(MeaningEffect.Xor, Word, [word, SealAt(target, position, number, parameters)]));

        target.Mark(open);
        target.Return(word);
        target.End();
    }

    private static MeaningValue SealAt(
        IEngineTarget target, MeaningValue position, MeaningValue number, FormParameters parameters)
    {
        return new WordMixer(parameters).WriteMix(target, target.Read(TicketsOf(target), number), position);
    }

    private static MeaningValue WriteNumber(IEngineTarget target, MeaningValue position, FormParameters parameters)
    {
        return target.Compute(
            MeaningEffect.ShiftRight,
            Word,
            [
                target.Compute(
                    MeaningEffect.Subtract,
                    Word,
                    [position, target.Constant(Word, parameters.Number(FirstRecord))]),
                target.Constant(Word, parameters.Number(AddressShift))
            ]);
    }
}
