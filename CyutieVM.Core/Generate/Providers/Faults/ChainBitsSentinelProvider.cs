using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Faults;

/// <summary>
/// Returns a fault as a sentinel containing the bits of its chain. A receiver accepts it if its bit matches them.
/// </summary>
internal sealed partial class ChainBitsSentinelProvider : IFaultsForm
{
    public const string Name = "sentinel-over-chain-bits";

    private const string SentinelWithChain = "a-sentinel-carrying-the-bits-of-its-chain";
    private const string CatchBitMatch = "the-receiver-bit-meeting-the-carrier";
    private const string CountedFromProgram = "counted-from-the-program";

    private const string SentinelAt = "sentinel-at";

    private const string SentinelPattern = "sentinel-pattern";

    private const string BitStep = "bit-step";

    private const string BitOrigin = "bit-origin";

    private const string SpanBit = "faultHeld";
    private const string OpenLocation = "faultOpen";
    private const string UnwindingLocation = ReachableFaults.WalkingLocation;

    private const string SentinelRoutine = "answerIsAFault";
    private const string NameRoutine = "nameOfAnAnswer";

    private const long AllOnes = -1;

    private const long NoReceiver = -1;

    private const int LeastSentinelBit = 48;

    private const int SentinelBitSpan = 8;

    private const int BitsBelow = 48;

    private const int RaiseCost = 3;

    private const int ContinuesOutward = 6;

    private const int ContinuesAlone = 5;

    private const int ObjectCost = 1;

    private const int KeyCost = 2;

    private const ulong Domain = 0x43_48_42_49_54_53_45_4EUL;

    private static readonly long[] Steps = [1, 5, 7, 11, 13, 17, 19, 23, 25, 29, 31, 35, 37, 41, 43, 47];

    private static readonly MeaningType Word = ReachableFaults.Word;

    public Requirement Requirement => Requirement.Faults;

    public string Form => Name;

    public string Carrier => SentinelWithChain;

    public IReadOnlyCollection<string> Capabilities { get; } = [ReachableFaults.FaultReachable];
    /// <inheritdoc />
    public bool EmitsPerSlot => false;

    public IReadOnlyCollection<ENodeOp> PricedOperations { get; } =
        [ENodeOp.RaiseIf, ENodeOp.ExceptionObject, ENodeOp.ExceptionKey];

    public IReadOnlyList<FormNeed> Requires { get; } =
        [new FormNeed(Requirement.Activation, Activations.ActivationRecords)];

    public FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, Domain);
        var bound = chosenSoFar.Set.ActivationBound;
        var chains = chosenSoFar.Set.Faults;
        var sentinel = LeastSentinelBit + (int)(words.Next() % SentinelBitSpan);
        var pattern = unchecked((long)words.Next()) & Above(sentinel) & long.MaxValue;
        if (chains.Count > BitsBelow)
            throw new FormCompositionException(
                $"The Faults form '{Name}' gives every fault its own bit among {BitsBelow} but this build names "
                + $"{chains.Count} faults.");

        var parameters = FormParameters.None
            .WithChoice(ReachableFaults.Stored, SentinelWithChain)
            .WithChoice(ReachableFaults.AcceptanceBy, CatchBitMatch)
            .WithChoice(ReachableFaults.PendingFinallysIn, CountedFromProgram)
            .WithNumber(ReachableFaults.ActivationBound, bound)
            .WithNumber(ReachableFaults.Named, chains.Count)
            .WithNumber(ReachableFaults.Handover, EmitsHandover(bound) ? 1 : 0)
            .WithNumber(SentinelAt, sentinel)
            .WithNumber(SentinelPattern, pattern | (1L << sentinel))
            .WithNumber(BitStep, Steps[(int)(words.Next() % (ulong)Steps.Length)])
            .WithNumber(BitOrigin, (long)(words.Next() % BitsBelow));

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

    public long GetCarrier(int name, FormParameters parameters)
    {
        ReachableFaults.ChainsOf(parameters).AssertName(name, "the fault raised");

        return parameters.Number(SentinelPattern) | Positioned(name, parameters);
    }

    public long Accepting(MeaningOp receiver, FormParameters parameters)
    {
        var accepted = ReachableFaults.Accepted(receiver, Name);

        return accepted == FaultChains.Everything ? Under(BitsBelow) : Bit(accepted, parameters);
    }

    public bool Accepts(int name, MeaningOp receiver, FormParameters parameters)
    {
        return (GetCarrier(name, parameters) & Accepting(receiver, parameters) & Under(BitsBelow)) != 0;
    }

    public void WriteRaise(
        IReadOnlyList<ApiMethod> reachable,
        int name,
        MeaningValue fault,
        IEngineTarget target,
        FormParameters parameters) =>
        ReachableFaults.WriteRaise(reachable, name, fault, target, parameters, GetCarrier(name, parameters), Name);

    public void WriteAll(
        IReadOnlyList<ApiMethod> reachable,
        IReadOnlyList<CatchReceiver> receivers,
        IEngineTarget target,
        FormParameters parameters)
    {
        foreach (var receiver in receivers)
        {
            ReachableFaults.AssertPosition(receiver.At, "the receiver a region surrounds", Name);
            if (receiver.PendingRun is { } owed && owed != receiver.At)
                throw new EmissionException(
                    $"The Faults form '{Name}' transfers control where a region says. This region has the outstanding "
                    + $"run at {owed} while it is at {receiver.At}.");

            target.Call(
                reachable[FaultRoutines.Record],
                [target.Constant(Word, receiver.Named), target.Constant(Word, receiver.At)]);
        }
    }

    public MeaningValue WriteInFlight(
        IReadOnlyList<ApiMethod> reachable, IEngineTarget target, FormParameters parameters)
    {
        return target.Call(reachable[FaultRoutines.Carrier], [])
               ?? throw new EmissionException(
                   $"The Faults form '{Name}' stores the carrier under which a fault reached a receiver but the "
                   + "routine that returns it returned nothing.");
    }

    public MeaningValue WriteLiveInFlight(
        IReadOnlyList<ApiMethod> reachable, IEngineTarget target, FormParameters parameters)
    {
        return target.Call(reachable[FaultRoutines.InFlight], [])
               ?? throw new EmissionException(
                   $"The Faults form '{Name}' stores the object of the fault in flight but the routine that names it "
                   + "returned nothing.");
    }

    public MeaningValue WriteAccepts(
        IReadOnlyList<ApiMethod> reachable,
        MeaningOp receiver,
        MeaningValue carrier,
        IEngineTarget target,
        FormParameters parameters) =>
        ReachableFaults.WriteAccepts(reachable, carrier, target, Accepting(receiver, parameters));

    public void WriteClear(
        IReadOnlyList<ApiMethod> reachable,
        long at,
        IEngineTarget target,
        FormParameters parameters)
    {
        ReachableFaults.AssertPosition(at, "an obligation of an activation", Name);
        target.Call(reachable[FaultRoutines.Clear], [target.Constant(Word, at)]);
    }

    public void WriteCarriesOn(
        IReadOnlyList<ApiMethod> reachable,
        CatchReceiver? receiver,
        IEngineTarget target,
        FormParameters parameters)
    {
        if (receiver is { } taking)
            ReachableFaults.AssertPosition(taking.At, "the receiver a fault reaches", Name);

        target.Call(
            reachable[FaultRoutines.Continue],
            [target.Constant(Word, receiver is { } reached ? reached.At : NoReceiver)]);
    }

    public MeaningValue WriteUnwinding(
        IReadOnlyList<ApiMethod> reachable, IEngineTarget target, FormParameters parameters)
    {
        return target.Call(reachable[FaultRoutines.Unwinding], [])
               ?? throw new EmissionException(
                   $"The Faults form '{Name}' stores whether a fault is walking the nesting but the routine that reads "
                   + "it returned nothing.");
    }

    public void WriteLeave(
        IReadOnlyList<ApiMethod> reachable, IEngineTarget target, FormParameters parameters)
    {
        target.Call(reachable[FaultRoutines.Leave], []);
    }

    public void WriteCrossed(
        IReadOnlyList<ApiMethod> reachable,
        MeaningValue fault,
        MeaningValue carrier,
        IEngineTarget target,
        FormParameters parameters)
    {
        target.Call(reachable[FaultRoutines.Escape], [fault, carrier]);
    }

    private static long Positioned(int name, FormParameters parameters)
    {
        var carried = 0L;
        foreach (var named in ReachableFaults.ChainsOf(parameters).Chain(name)) carried |= Bit(named, parameters);

        return carried;
    }

    private static long Bit(int name, FormParameters parameters)
    {
        return 1L << (int)((name * parameters.Number(BitStep) + parameters.Number(BitOrigin)) % BitsBelow);
    }

    private static long Above(int bit)
    {
        return unchecked((long)~((1UL << bit) - 1UL));
    }
}
