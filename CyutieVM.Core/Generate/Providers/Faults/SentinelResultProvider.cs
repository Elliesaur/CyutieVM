using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Faults;

/// <summary>
/// Returns a fault as a sentinel that the caller checks. A receiver accepts it by a span of a chosen order.
/// </summary>
internal sealed partial class SentinelResultProvider : IFaultsForm
{
    public const string Name = "sentinel-answer";

    private const string SentinelInResult = "a-sentinel-the-answer-carries";
    private const string OrderSpan = "a-span-of-the-chosen-order";
    private const string CountedFromProgram = "counted-from-the-program";

    private const string SentinelAt = "sentinel-at";

    private const string SentinelPattern = "sentinel-pattern";

    private const string OrderOrigin = "order-origin";

    private const string OrderStep = "order-step";

    private const string SpanAt = "span-at";

    private const string SpanBit = "faultHeld";
    private const string OpenLocation = "faultOpen";
    private const string UnwindingLocation = ReachableFaults.WalkingLocation;

    private const string SentinelRoutine = "answerIsAFault";
    private const string NameRoutine = "nameOfAnAnswer";

    private const long AllOnes = -1;

    private const long NoReceiver = -1;

    private const int LeastSentinelBit = 48;

    private const int SentinelBitSpan = 8;

    private const int LeastSpanBit = 32;

    private const int SpanBitSpan = 8;

    private const int LeastOrigin = 1;

    private const int OriginSpan = 64;

    private const int StepSpan = 4;

    private const int RaiseCost = 3;

    private const int ContinuesOutward = 6;

    private const int ContinuesAlone = 5;

    private const int ObjectCost = 1;

    private const int KeyCost = 2;

    private const ulong Domain = 0x53_45_4E_54_49_4E_45_4CUL;

    private static readonly MeaningType Word = ReachableFaults.Word;

    public Requirement Requirement => Requirement.Faults;

    public string Form => Name;

    public string Carrier => SentinelInResult;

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
        var (index, extent) = chains.Preorder(words);

        var parameters = FormParameters.None
            .WithChoice(ReachableFaults.Stored, SentinelInResult)
            .WithChoice(ReachableFaults.AcceptanceBy, OrderSpan)
            .WithChoice(ReachableFaults.PendingFinallysIn, CountedFromProgram)
            .WithNumber(ReachableFaults.ActivationBound, bound)
            .WithNumber(ReachableFaults.Named, chains.Count)
            .WithNumber(ReachableFaults.Handover, EmitsHandover(bound) ? 1 : 0)
            .WithNumber(SentinelAt, sentinel)
            .WithNumber(SentinelPattern, pattern | (1L << sentinel))
            .WithNumber(OrderOrigin, LeastOrigin + (long)(words.Next() % OriginSpan))
            .WithNumber(OrderStep, 1 + 2 * (long)(words.Next() % StepSpan))
            .WithNumber(SpanAt, LeastSpanBit + (long)(words.Next() % SpanBitSpan));

        for (var name = 0; name < chains.Count; name++)
            parameters = parameters
                .WithNumber(At(name), index[name])
                .WithNumber(Below(name), extent[name]);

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
        var step = parameters.Number(OrderStep);
        var opens = accepted == FaultChains.Everything
            ? parameters.Number(OrderOrigin)
            : Positioned(accepted, parameters);

        var reaches = step * (accepted == FaultChains.Everything
            ? ReachableFaults.ChainsOf(parameters).Count
            : parameters.Number(Below(accepted)));

        return opens | (reaches << (int)parameters.Number(SpanAt));
    }

    public bool Accepts(int name, MeaningOp receiver, FormParameters parameters)
    {
        var accepting = Accepting(receiver, parameters);
        var at = (int)parameters.Number(SpanAt);
        var position = GetCarrier(name, parameters) & Under(parameters.Number(SentinelAt));
        var distance = unchecked(position - (accepting & Under(at)));
        var reaches = (long)((ulong)accepting >> at);

        return distance >= 0 && unchecked(reaches - 1 - distance) >= 0;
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
            ReachableFaults.AssertPosition(receiver.At, "the receiver of a region", Name);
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
        return parameters.Number(OrderOrigin) + parameters.Number(OrderStep) * parameters.Number(At(name));
    }

    private static long Above(int bit)
    {
        return unchecked((long)~((1UL << bit) - 1UL));
    }

    private static string At(int name)
    {
        return $"name-{name}-at";
    }

    private static string Below(int name)
    {
        return $"name-{name}-below";
    }
}
