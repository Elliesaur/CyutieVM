using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Faults;

internal sealed partial class CarrierAndClauseTableProvider
{
    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        build.Publish(Requirement.Faults, Write(target, ReachableFaults.Records(build), parameters));
    }

    private EngineApi Write(
        IEngineTarget target, IReadOnlyList<ApiMethod> records, FormParameters parameters)
    {
        var table = target.DeclareExtent(TableLocation, Word, (int)parameters.Number(TableLocations));
        var carrier = target.DeclareState(CarrierLocation, Word);
        var held = target.DeclareState(SpanBit, MeaningType.Reference);
        var unwinding = target.DeclareState(UnwindingLocation, Word);

        var field = target.DeclareRoutine(FieldRoutine, Word, [Word, Word]);
        var lands = target.DeclareRoutine(LandsRoutine, Word, [Word]);

        var inFlight = FaultInFlight.Declare(target);
        var family = ReachableFaults.Declared(target);

        WriteField(target, field, parameters);
        WriteLanding(target, lands, field, records, table, parameters);

        WriteRaising(target, family[FaultRoutines.Raise], carrier, held, unwinding);
        WriteAcceptance(target, family[FaultRoutines.Accepts]);
        WriteClearRoutine(target, family[FaultRoutines.Clear], records, unwinding);
        WriteEscaping(target, family[FaultRoutines.Escape], family[FaultRoutines.Raise]);
        WriteRecord(target, family[FaultRoutines.Record], field, table, parameters);
        WriteStored(target, family[FaultRoutines.Carrier], carrier);
        WriteInFlight(target, family[FaultRoutines.InFlight], inFlight, carrier, held);
        WriteContinues(
            target, family[FaultRoutines.Continue], lands, records, held, carrier, unwinding,
            parameters.Number(ReachableFaults.Handover) != 0);
        WriteUnwinding(target, family[FaultRoutines.Unwinding], unwinding);
        WriteLeaving(target, family[FaultRoutines.Leave], held, carrier, unwinding);

        return EngineApi.Empty.Exposing(ReachableFaults.FaultReachable, family);
    }

    private static void WriteField(IEngineTarget target, ApiMethod field, FormParameters parameters)
    {
        var (clause, word) = target.Begin(field);
        var along = target.Compute(
            MeaningEffect.Multiply,
            Word,
            [clause, target.Constant(Word, parameters.Number(DescriptorWidth))]);

        target.Return(
            WordMasks.Sum(
                target,
                WordMasks.Sum(target, along, word),
                target.Constant(Word, parameters.Number(TableOrigin))));

        target.End();
    }

    private static void WriteAcceptance(IEngineTarget target, ApiMethod accepts)
    {
        var (raised, accepted) = target.Begin(accepts);
        target.Return(
            WordMasks.AnyBitSet(target, WordMasks.Both(target, raised, accepted)));

        target.End();
    }

    private static void WriteLanding(
        IEngineTarget target,
        ApiMethod lands,
        ApiMethod field,
        IReadOnlyList<ApiMethod> records,
        ApiState table,
        FormParameters parameters)
    {
        var received = target.Begin(lands);
        var ran = target.Label();
        var slot = received[0];
        var ended = WordMasks.Not(
            target,
            WordMasks.AtMost(target, slot, target.Constant(Word, parameters.Number(Clauses) - 1)));

        target.GoToWhen(ended, true, ran);
        target.Call(
            records[ActivationRoutines.Begin], [Field(target, table, field, slot, parameters.Number(ReceiverAt))]);
        target.Return(target.Constant(Word, AllOnes));

        target.Mark(ran);
        target.Return(target.Constant(Word, 0));
        target.End();
    }

    private static void WriteRaising(
        IEngineTarget target, ApiMethod raises, ApiState carrier, ApiState held, ApiState unwinding)
    {
        var (name, fault) = target.Begin(raises);
        target.Write(held, fault);
        target.Write(carrier, name);
        target.Write(unwinding, target.Constant(Word, AllOnes));
        target.Return(null);
        target.End();
    }

    private static void WriteContinues(
        IEngineTarget target,
        ApiMethod carriesOn,
        ApiMethod lands,
        IReadOnlyList<ApiMethod> records,
        ApiState held,
        ApiState carrier,
        ApiState unwinding,
        bool handover)
    {
        var slot = target.Begin(carriesOn)[0];
        var taken = target.Label();
        var done = target.Label();

        target.GoToWhen(WordMasks.AnyBitSet(target, target.Read(unwinding)), false, done);

        var took = target.Call(lands, [slot])
                   ?? throw new EmissionException("A landing returns an integer and this one returned none.");

        target.GoToWhen(took, true, taken);
        if (handover)
        {
            target.Call(records[ActivationRoutines.Leave], []);
            target.Return(null);
        }
        else
        {
            EngineRefusal.Raise(
                target, EngineRefusal.FaultEscaped, target.Read(held), target.Read(carrier));
        }

        target.Mark(taken);
        target.Write(unwinding, target.Constant(Word, 0));

        target.Mark(done);
        target.Return(null);
        target.End();
    }

    private static void WriteUnwinding(IEngineTarget target, ApiMethod unwound, ApiState unwinding)
    {
        target.Begin(unwound);
        target.Return(target.Read(unwinding));
        target.End();
    }

    private static void WriteLeaving(
        IEngineTarget target,
        ApiMethod left,
        ApiState held,
        ApiState carrier,
        ApiState unwinding)
    {
        target.Begin(left);
        var past = target.Label();
        target.GoToWhen(WordMasks.AnyBitSet(target, target.Read(unwinding)), false, past);
        EngineRefusal.Raise(
            target, EngineRefusal.FaultEscaped, target.Read(held), target.Read(carrier));

        target.Mark(past);
        target.Return(null);
        target.End();
    }

    private static void WriteClearRoutine(
        IEngineTarget target,
        ApiMethod clears,
        IReadOnlyList<ApiMethod> records,
        ApiState unwinding)
    {
        var position = target.Begin(clears)[0];
        target.Write(unwinding, target.Constant(Word, 0));
        target.Call(records[ActivationRoutines.Begin], [position]);
        target.Return(null);
        target.End();
    }

    private static void WriteEscaping(IEngineTarget target, ApiMethod escapes, ApiMethod raises)
    {
        var (fault, name) = target.Begin(escapes);
        target.Call(raises, [name, fault]);
        target.Return(null);
        target.End();
    }

    private static void WriteRecord(
        IEngineTarget target,
        ApiMethod initializes,
        ApiMethod field,
        ApiState table,
        FormParameters parameters)
    {
        var (clause, position) = target.Begin(initializes);
        RecordClause(target, table, field, clause, parameters.Number(ReceiverAt), position);
        target.Return(null);
        target.End();
    }

    private static void WriteStored(IEngineTarget target, ApiMethod carried, ApiState carrier)
    {
        target.Begin(carried);
        target.Return(target.Read(carrier));
        target.End();
    }

    private static void WriteInFlight(
        IEngineTarget target, ApiMethod holding, ApiMethod inFlight, ApiState carrier, ApiState held)
    {
        target.Begin(holding);
        target.Return(
            target.Call(inFlight, [target.Read(held), target.Read(carrier)])
            ?? throw new EmissionException(
                "The object of a fault in flight is named by an integer and this host call returned none."));

        target.End();
    }

    private static void RecordClause(
        IEngineTarget target,
        ApiState table,
        ApiMethod field,
        MeaningValue slot,
        long at,
        MeaningValue word)
    {
        target.Write(
            table,
            word,
            target.Call(field, [slot, target.Constant(Word, at)])
            ?? throw new EmissionException("A location is an integer and this routine returned none."));
    }

    private static MeaningValue Field(
        IEngineTarget target, ApiState table, ApiMethod field, MeaningValue slot, long at)
    {
        var where = target.Call(field, [slot, target.Constant(Word, at)])
                    ?? throw new EmissionException("A location is an integer and this routine returned none.");

        return target.Read(table, where);
    }
}
