using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Masked;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Faults;

/// <summary>
///     Passes a fault outward as the result of each activation it leaves. A form above it decides what a fault is
///     called and what a receiver accepts.
/// </summary>
internal abstract partial class SentinelProvider : IFaultsForm
{
    private const string CountedFromProgram = "counted-from-the-program";

    protected const string SentinelAt = "sentinel-at";

    protected const string SentinelPattern = "sentinel-pattern";

    protected const string SpanBit = "faultHeld";
    protected const string OpenLocation = "faultOpen";
    private const string UnwindingLocation = ReachableFaults.WalkingLocation;

    private const string SentinelRoutine = "answerIsAFault";
    private const string NameRoutine = "nameOfAnAnswer";

    protected const long AllOnes = -1;

    private const long NoReceiver = -1;

    private const int LeastSentinelBit = 48;

    private const int SentinelBitSpan = 8;

    private const int RaiseCost = 3;

    private const int ContinuesOutward = 6;

    private const int ContinuesAlone = 5;

    private const int ObjectCost = 1;

    private const int KeyCost = 2;

    protected static readonly MeaningType Word = ReachableFaults.Word;

    public Requirement Requirement => Requirement.Faults;

    public abstract string Form { get; }

    public abstract string Carrier { get; }

    public IReadOnlyCollection<string> Capabilities { get; } = [ReachableFaults.FaultReachable];
    /// <inheritdoc />
    public bool EmitsPerSlot => false;

    public IReadOnlyCollection<ENodeOp> PricedOperations { get; } =
        [ENodeOp.RaiseIf, ENodeOp.ExceptionObject, ENodeOp.ExceptionKey];

    public IReadOnlyList<FormNeed> Requires { get; } =
        [new FormNeed(Requirement.Activation, Activations.ActivationRecords)];

    protected abstract ulong Domain { get; }

    /// <summary>Gets how a receiver says what it accepts.</summary>
    protected abstract string AcceptedBy { get; }

    public FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, Domain);
        var bound = chosenSoFar.Set.ActivationBound;
        var chains = chosenSoFar.Set.Faults;
        var sentinel = LeastSentinelBit + (int)(words.Next() % SentinelBitSpan);
        var pattern = unchecked((long)words.Next()) & Above(sentinel) & long.MaxValue;
        var parameters = FormParameters.None
            .WithChoice(ReachableFaults.Stored, Carrier)
            .WithChoice(ReachableFaults.AcceptanceBy, AcceptedBy)
            .WithChoice(ReachableFaults.PendingFinallysIn, CountedFromProgram)
            .WithNumber(ReachableFaults.ActivationBound, bound)
            .WithNumber(ReachableFaults.Named, chains.Count)
            .WithNumber(ReachableFaults.Handover, EmitsHandover(bound) ? 1 : 0)
            .WithNumber(SentinelAt, sentinel)
            .WithNumber(SentinelPattern, pattern | (1L << sentinel));

        parameters = Numbered(parameters, chains, words);
        parameters = ReachableFaults.Recording(chains, parameters);
        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters);
    }

    public IReadOnlyDictionary<ENodeOp, int> CostOf(FormParameters parameters)
    {
        var outward = parameters.Number(ReachableFaults.Handover) != 0;

        return new Dictionary<ENodeOp, int>
        {
            [ENodeOp.RaiseIf] =
                RaiseCost + (outward ? ContinuesOutward : ContinuesAlone),
            [ENodeOp.ExceptionObject] = ObjectCost,
            [ENodeOp.ExceptionKey] = KeyCost
        };
    }

    public bool EmitsHandover(int bound)
    {
        return bound > ReachableFaults.Alone;
    }

    public int Capacity(FormParameters parameters)
    {
        return (int)parameters.Number(ReachableFaults.Named);
    }

    public abstract long GetCarrier(int name, FormParameters parameters);

    public abstract long Accepting(MeaningOp receiver, FormParameters parameters);

    public abstract bool Accepts(int name, MeaningOp receiver, FormParameters parameters);

    public virtual void WriteRaise(
        IReadOnlyList<ApiMethod> reachable,
        MeaningValue carrier,
        MeaningValue fault,
        IEngineTarget target,
        FormParameters parameters,
        Func<MeaningValue, MaskedArithmetic?> masks) =>
        ReachableFaults.WriteRaise(reachable, carrier, fault, target, Form);

    public void WriteAll(
        IReadOnlyList<ApiMethod> reachable,
        IReadOnlyList<CatchReceiver> receivers,
        IEngineTarget target,
        FormParameters parameters)
    {
        foreach (var receiver in receivers)
        {
            ReachableFaults.AssertPosition(receiver.At, "the receiver of a region", Form);
            if (receiver.PendingRun is { } owed && owed != receiver.At)
                throw new EmissionException(
                    $"The Faults form '{Form}' transfers control where a region says. This region has the outstanding "
                    + $"run at {owed} while it is at {receiver.At}.");

            target.Call(
                reachable[FaultRoutines.Record],
                [target.Constant(Word, receiver.Named), target.Constant(Word, receiver.At)]);
        }
    }

    public virtual MeaningValue WriteInFlight(
        IReadOnlyList<ApiMethod> reachable, IEngineTarget target, FormParameters parameters)
    {
        return target.Call(reachable[FaultRoutines.Carrier], [])
               ?? throw new EmissionException(
                   $"The Faults form '{Form}' stores the carrier under which a fault reached a receiver but the "
                   + "routine that returns it returned nothing.");
    }

    public virtual MeaningValue WriteLiveInFlight(
        IReadOnlyList<ApiMethod> reachable,
        IEngineTarget target,
        FormParameters parameters,
        Func<MeaningValue, MaskedArithmetic?> masks)
    {
        return target.Call(reachable[FaultRoutines.InFlight], [])
               ?? throw new EmissionException(
                   $"The Faults form '{Form}' stores the object of the fault in flight but the routine that names it "
                   + "returned nothing.");
    }

    public virtual MeaningValue WriteAccepts(
        IReadOnlyList<ApiMethod> reachable,
        MeaningValue accepting,
        MeaningValue carrier,
        IEngineTarget target,
        FormParameters parameters,
        Func<MeaningValue, MaskedArithmetic?> masks) =>
        ReachableFaults.WriteAccepts(reachable, carrier, target, accepting);

    public void WriteClear(
        IReadOnlyList<ApiMethod> reachable,
        long at,
        IEngineTarget target,
        FormParameters parameters)
    {
        ReachableFaults.AssertPosition(at, "an obligation of an activation", Form);
        target.Call(reachable[FaultRoutines.Clear], [target.Constant(Word, at)]);
    }

    public void WriteCarriesOn(
        IReadOnlyList<ApiMethod> reachable,
        CatchReceiver? receiver,
        IEngineTarget target,
        FormParameters parameters)
    {
        if (receiver is { } taking)
            ReachableFaults.AssertPosition(taking.At, "the receiver a fault reaches", Form);

        target.Call(
            reachable[FaultRoutines.Continue],
            [target.Constant(Word, receiver is { } reached ? reached.At : NoReceiver)]);
    }

    public MeaningValue WriteUnwinding(
        IReadOnlyList<ApiMethod> reachable, IEngineTarget target, FormParameters parameters)
    {
        return target.Call(reachable[FaultRoutines.Unwinding], [])
               ?? throw new EmissionException(
                   $"The Faults form '{Form}' stores whether a fault is walking the nesting but the routine that reads "
                   + "it returned nothing.");
    }

    public void WriteLeave(
        IReadOnlyList<ApiMethod> reachable, IEngineTarget target, FormParameters parameters)
    {
        target.Call(reachable[FaultRoutines.Leave], []);
    }

    public virtual long HostSeal(FormParameters parameters)
    {
        return 0;
    }

    public virtual MeaningValue? WriteCode(IEngineTarget target, FormParameters parameters)
    {
        return null;
    }

    /// <summary>Adds the numbers a carrier and an acceptance are made from.</summary>
    protected abstract FormParameters Numbered(FormParameters parameters, FaultChains chains, WordStream words);

    protected static long Above(int bit)
    {
        return unchecked((long)~((1UL << bit) - 1UL));
    }
}
