using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Lift;

internal static class MeaningLift
{
    public static MeaningLiftOutcome Take(MeaningLiftTally tally, Func<LiftedMethod> read)
    {
        MeaningProgram program;
        try
        {
            program = new MeaningAssembler().Assemble(read());
        }
        catch (MeaningLiftRefusal refused)
        {
            tally.Declined(refused.Message);

            return new MeaningLiftOutcome(null, refused.Message);
        }
        catch (InvalidOperationException notFormFree)
        {
            // A program the assertion rejects is a defect in the lift.
            var unfree = $"the program was not form free: {notFormFree.Message}";
            tally.Declined(unfree);

            return new MeaningLiftOutcome(null, unfree);
        }
        catch (Exception raised) when (raised is UnsupportedIlException or NotSupportedException
                                          or KeyNotFoundException or IndexOutOfRangeException
                                          or ArgumentException)
        {
            tally.Declined(raised.Message);

            return new MeaningLiftOutcome(null, raised.Message);
        }

        tally.Add(program);

        return new MeaningLiftOutcome(program, null);
    }
}
