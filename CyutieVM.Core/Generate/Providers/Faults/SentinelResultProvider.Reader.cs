using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Faults;

internal sealed partial class SentinelResultProvider
{
    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        build.Publish(Requirement.Faults, Write(target, ReachableFaults.Access(build), parameters));
    }

    private EngineApi Write(
        IEngineTarget target, ActivationAccess access, FormParameters parameters)
    {
        var held = target.DeclareState(SpanBit, MeaningType.Reference);
        var open = target.DeclareState(OpenLocation, Word);
        var unwinding = target.DeclareState(UnwindingLocation, Word);

        var sentinel = target.DeclareRoutine(SentinelRoutine, Word, [Word]);
        var named = target.DeclareRoutine(NameRoutine, Word, [Word]);

        var inFlight = FaultInFlight.Declare(target);
        var family = ReachableFaults.Declared(target);

        WriteSentinel(target, sentinel, parameters);
        WriteName(target, named, parameters);
        WriteRaising(target, family[FaultRoutines.Raise], held, open, unwinding);
        WriteAcceptance(target, family[FaultRoutines.Accepts], parameters);
        WriteClearRoutine(target, family[FaultRoutines.Clear], access.Records, unwinding);
        WriteEscaping(target, family[FaultRoutines.Escape], family[FaultRoutines.Raise]);
        WriteRecord(target, family[FaultRoutines.Record]);
        WriteStored(target, family[FaultRoutines.Carrier], open);
        WriteInFlight(target, family[FaultRoutines.InFlight], inFlight, open, held);
        WriteContinues(target, family[FaultRoutines.Continue], access, held, open, unwinding, parameters);
        WriteUnwinding(target, family[FaultRoutines.Unwinding], unwinding);
        WriteLeaving(target, family[FaultRoutines.Leave], held, open, unwinding);

        return EngineApi.Empty.Exposing(ReachableFaults.FaultReachable, family);
    }

    private static void WriteInFlight(
        IEngineTarget target, ApiMethod holding, ApiMethod inFlight, ApiState open, ApiState held)
    {
        target.Begin(holding);
        target.Return(
            target.Call(inFlight, [target.Read(held), target.Read(open)])
            ?? throw new EmissionException(
                "The object of a fault in flight is named by an integer and this host call returned none."));

        target.End();
    }

    private static void WriteRecord(IEngineTarget target, ApiMethod initializes)
    {
        target.Begin(initializes);
        target.Return(null);
        target.End();
    }

    private static void WriteStored(IEngineTarget target, ApiMethod carried, ApiState open)
    {
        target.Begin(carried);
        target.Return(target.Read(open));
        target.End();
    }

    private static void WriteSentinel(
        IEngineTarget target, ApiMethod sentinel, FormParameters parameters)
    {
        var name = target.Begin(sentinel)[0];
        target.Return(Sentinel(target, name, parameters));
        target.End();
    }

    private static void WriteName(IEngineTarget target, ApiMethod named, FormParameters parameters)
    {
        var result = target.Begin(named)[0];
        target.Return(
            WordMasks.Both(
                target, result, target.Constant(Word, Under(parameters.Number(SentinelAt)))));

        target.End();
    }

    private static void WriteAcceptance(
        IEngineTarget target, ApiMethod accepts, FormParameters parameters)
    {
        var (raised, accepted) = target.Begin(accepts);
        var at = parameters.Number(SpanAt);
        var position = WordMasks.Both(
            target, raised, target.Constant(Word, Under(parameters.Number(SentinelAt))));

        var opens = WordMasks.Both(target, accepted, target.Constant(Word, Under(at)));
        var reaches = target.Compute(
            MeaningEffect.ShiftRight, Word, [accepted, target.Constant(Word, at)]);

        target.Return(
            WordMasks.AtMost(
                target,
                target.Compute(MeaningEffect.Subtract, Word, [position, opens]),
                target.Compute(
                    MeaningEffect.Subtract, Word, [reaches, target.Constant(Word, 1)])));

        target.End();
    }

    private static void WriteRaising(
        IEngineTarget target, ApiMethod raises, ApiState held, ApiState open, ApiState unwinding)
    {
        var (name, fault) = target.Begin(raises);
        target.Write(held, fault);
        target.Write(open, name);
        target.Write(unwinding, target.Constant(Word, AllOnes));
        target.Return(null);
        target.End();
    }

    private static void WriteContinues(
        IEngineTarget target,
        ApiMethod carriesOn,
        ActivationAccess access,
        ApiState held,
        ApiState open,
        ApiState unwinding,
        FormParameters parameters)
    {
        var slot = target.Begin(carriesOn)[0];
        var outward = target.Label();
        var done = target.Label();

        target.GoToWhen(WordMasks.AnyBitSet(target, target.Read(unwinding)), false, done);
        target.GoToWhen(WordMasks.Clear(target, slot), false, outward);
        target.Write(unwinding, target.Constant(Word, 0));
        target.Call(access.Records[ActivationRoutines.Begin], [slot]);
        target.Return(null);

        target.Mark(outward);
        if (parameters.Number(ReachableFaults.Handover) == 0)
        {
            EngineRefusal.Raise(
                target, EngineRefusal.FaultEscaped, target.Read(held), target.Read(open));
        }
        else
        {
            access.WritePassResult(target, target.Read(open));
            target.Call(access.Records[ActivationRoutines.Leave], []);
        }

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
        ApiState open,
        ApiState unwinding)
    {
        target.Begin(left);
        var past = target.Label();
        target.GoToWhen(WordMasks.AnyBitSet(target, target.Read(unwinding)), false, past);
        EngineRefusal.Raise(
            target, EngineRefusal.FaultEscaped, target.Read(held), target.Read(open));

        target.Mark(past);
        target.Return(null);
        target.End();
    }

    private static void WriteClearRoutine(
        IEngineTarget target, ApiMethod clears, IReadOnlyList<ApiMethod> records, ApiState unwinding)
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

    private static MeaningValue Sentinel(
        IEngineTarget target, MeaningValue result, FormParameters parameters)
    {
        return WordMasks.Same(
            target,
            WordMasks.Both(
                target, result, target.Constant(Word, Above((int)parameters.Number(SentinelAt)))),
            target.Constant(Word, parameters.Number(SentinelPattern)));
    }

    private static long Under(long bit)
    {
        return unchecked((long)((1UL << (int)bit) - 1UL));
    }
}
