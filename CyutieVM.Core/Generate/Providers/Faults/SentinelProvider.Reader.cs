using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Faults;

internal abstract partial class SentinelProvider
{
    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        build.Publish(Requirement.Faults, Write(target, ReachableFaults.Access(build), parameters));
    }

    private EngineApi Write(
        IEngineTarget target, ActivationAccess access, FormParameters parameters)
    {
        var held = target.DeclareState(SpanBit, MeaningType.Reference);
        var open = DeclareOpen(target, parameters);
        var unwinding = DeclareFlag(target, parameters);

        var sentinel = target.DeclareRoutine(SentinelRoutine, Word, [Word]);
        var named = target.DeclareRoutine(NameRoutine, Word, [Word]);

        var family = ReachableFaults.Declared(target);

        WriteSentinel(target, sentinel, parameters);
        WriteName(target, named, parameters);
        WriteRaising(target, family[FaultRoutines.Raise], held, open, unwinding, parameters);
        WriteAcceptance(target, family[FaultRoutines.Accepts], parameters);
        WriteClearRoutine(target, family[FaultRoutines.Clear], access.Records, unwinding);
        WriteRecord(target, family[FaultRoutines.Record]);
        WriteStored(target, family[FaultRoutines.Carrier], open);
        WriteInFlight(target, family[FaultRoutines.InFlight], family[FaultRoutines.Object], open, held, parameters);
        WriteContinues(target, family[FaultRoutines.Continue], access, held, open, unwinding, parameters);
        WriteUnwinding(target, family[FaultRoutines.Unwinding], unwinding);
        WriteLeaving(target, family[FaultRoutines.Leave], held, open, unwinding, parameters);

        return EngineApi.Empty.Exposing(ReachableFaults.FaultReachable, family);
    }

    private void WriteInFlight(
        IEngineTarget target,
        ApiMethod holding,
        ApiMethod inFlight,
        IKeptWord open,
        ApiState held,
        FormParameters parameters)
    {
        target.Begin(holding);
        target.Return(
            target.Call(
                inFlight,
                [target.Read(held), WriteGiven(target, open.Read(target), parameters), target.Constant(Word, 0)])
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

    private static void WriteStored(IEngineTarget target, ApiMethod carried, IKeptWord open)
    {
        target.Begin(carried);
        target.Return(open.Read(target));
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

    public virtual IKeptWord FlagOf(IEngineTarget target, FormParameters parameters)
    {
        return new PlainWord(ReachableFaults.StateOf(target, UnwindingLocation));
    }

    /// <summary>Declares where the carrier of the fault in flight is kept.</summary>
    protected virtual IKeptWord DeclareOpen(IEngineTarget target, FormParameters parameters)
    {
        return new PlainWord(target.DeclareState(OpenLocation, Word));
    }

    /// <summary>Declares where it is kept whether a fault walks. It is all ones or zero.</summary>
    protected virtual IKeptWord DeclareFlag(IEngineTarget target, FormParameters parameters)
    {
        return new PlainWord(target.DeclareState(UnwindingLocation, Word));
    }

    /// <summary>Writes the carrier that is kept for the one a fault was raised with.</summary>
    protected virtual MeaningValue WriteNamed(
        IEngineTarget target, MeaningValue carrier, FormParameters parameters)
    {
        return carrier;
    }

    /// <summary>Writes the carrier a fault was raised with from the one that is kept.</summary>
    protected virtual MeaningValue WriteGiven(IEngineTarget target, MeaningValue carrier, FormParameters parameters)
    {
        return carrier;
    }

    /// <summary>Writes the carrier the host knows a fault by from the one that is kept.</summary>
    protected virtual MeaningValue WriteForHost(IEngineTarget target, MeaningValue carrier, FormParameters parameters)
    {
        return WriteGiven(target, carrier, parameters);
    }

    /// <summary>Writes the result of an activation that a fault leaves.</summary>
    protected virtual void WritePassed(IEngineTarget target, ActivationAccess access, IKeptWord open)
    {
        access.WritePassResult(target, open.Read(target));
    }

    /// <summary>Writes the routine that tests whether a receiver accepts a carrier.</summary>
    protected abstract void WriteAcceptance(IEngineTarget target, ApiMethod accepts, FormParameters parameters);

    private void WriteRaising(
        IEngineTarget target,
        ApiMethod raises,
        ApiState held,
        IKeptWord open,
        IKeptWord unwinding,
        FormParameters parameters)
    {
        var (name, fault) = target.Begin(raises);
        target.Write(held, fault);
        open.Write(target, WriteNamed(target, name, parameters));
        unwinding.Write(target, target.Constant(Word, AllOnes));
        target.Return(null);
        target.End();
    }

    private void WriteContinues(
        IEngineTarget target,
        ApiMethod carriesOn,
        ActivationAccess access,
        ApiState held,
        IKeptWord open,
        IKeptWord unwinding,
        FormParameters parameters)
    {
        var slot = target.Begin(carriesOn)[0];
        var outward = target.Label();
        var done = target.Label();

        target.GoToWhen(WordMasks.AnyBitSet(target, unwinding.Read(target)), false, done);
        target.GoToWhen(WordMasks.Clear(target, slot), false, outward);
        unwinding.Write(target, target.Constant(Word, 0));
        target.Call(access.Records[ActivationRoutines.Begin], [slot]);
        target.Return(null);

        target.Mark(outward);
        if (parameters.Number(ReachableFaults.Handover) == 0)
        {
            EngineRefusal.Raise(
                target,
                EngineRefusal.FaultEscaped,
                target.Read(held),
                WriteForHost(target, open.Read(target), parameters));
        }
        else
        {
            WritePassed(target, access, open);
            target.Call(access.Records[ActivationRoutines.Leave], []);
        }

        target.Mark(done);
        target.Return(null);
        target.End();
    }

    private static void WriteUnwinding(IEngineTarget target, ApiMethod unwound, IKeptWord unwinding)
    {
        target.Begin(unwound);
        target.Return(unwinding.Read(target));
        target.End();
    }

    private void WriteLeaving(
        IEngineTarget target,
        ApiMethod left,
        ApiState held,
        IKeptWord open,
        IKeptWord unwinding,
        FormParameters parameters)
    {
        target.Begin(left);
        var past = target.Label();
        target.GoToWhen(WordMasks.AnyBitSet(target, unwinding.Read(target)), false, past);
        EngineRefusal.Raise(
            target,
            EngineRefusal.FaultEscaped,
            target.Read(held),
            WriteForHost(target, open.Read(target), parameters));

        target.Mark(past);
        target.Return(null);
        target.End();
    }

    private static void WriteClearRoutine(
        IEngineTarget target, ApiMethod clears, IReadOnlyList<ApiMethod> records, IKeptWord unwinding)
    {
        var position = target.Begin(clears)[0];
        unwinding.Write(target, target.Constant(Word, 0));
        target.Call(records[ActivationRoutines.Begin], [position]);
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

    protected static long Under(long bit)
    {
        return unchecked((long)((1UL << (int)bit) - 1UL));
    }
}
