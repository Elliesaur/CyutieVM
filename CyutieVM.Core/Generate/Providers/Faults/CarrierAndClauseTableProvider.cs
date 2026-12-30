using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Faults;

/// <summary>
/// Stores a fault as the bits of its own chain and transfers control to a receiver from a table of positions.
/// </summary>
internal sealed partial class CarrierAndClauseTableProvider : IFaultsForm
{
    public const string Name = "carrier-and-clause-table";

    /// <summary>The number of descriptors in the table. It must be a power of two for the slot index mask.</summary>
    public const string Clauses = "clauses-held";

    private const string ChainBits = "the-bits-of-its-own-chain";
    private const string ClauseBitMatch = "the-clause-bit-meeting-the-carrier";
    private const string TableDescriptors = "descriptors-of-the-clause-table";

    private const string Capacitated = "bits-held";

    private const string BitStep = "bit-step";

    private const string BitOrigin = "bit-origin";

    private const string TableOrigin = "table-origin";

    private const string DescriptorWidth = "descriptor-width";

    private const string ReceiverAt = "receiver-at";

    private const string SlotFold = "slot-fold";

    private const string TableLocations = "table-locations";

    private const string TableLocation = "faultTable";
    private const string CarrierLocation = "faultCarrier";
    private const string SpanBit = "faultHeld";
    private const string UnwindingLocation = ReachableFaults.WalkingLocation;

    private const string FieldRoutine = "locationOfAClause";
    private const string LandsRoutine = "faultLandsAtAClause";

    private const long AllOnes = -1;

    private const long FaultBits = 63;

    private const int Fields = 1;

    private const int WidthSpan = 4;

    private const int LeastClauseBits = 3;

    private const int ClauseBitSpan = 2;

    private const int LeastOrigin = 1;

    private const int OriginSpan = 16;

    private const int RaiseCost = 3;

    private const int ContinuesCost = 5;

    private const int LandCost = 3;

    private const int ObjectCost = 1;

    private const int KeyCost = 1;

    private const ulong Domain = 0x43_4C_41_55_53_45_42_49UL;

    private static readonly MeaningType Word = ReachableFaults.Word;

    public Requirement Requirement => Requirement.Faults;

    public string Form => Name;

    public string Carrier => ChainBits;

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
        if (chains.Count > FaultBits)
            throw new FormCompositionException(
                $"The Faults form '{Name}' uses one bit per fault in a value of {FaultBits} bits but this build names "
                + $"{chains.Count} faults.");

        // Multiplying by an odd value maps names one to one over a power-of-two table. A table at least as large as the
        // receiver count gives each receiver its own descriptor.
        var least = Math.Max(LeastClauseBits, Bits(chosenSoFar.Set.Needed.Receivers));
        var clauses = 1 << (least + (int)(words.Next() % ClauseBitSpan));
        var width = Fields + (int)(words.Next() % WidthSpan);
        var fields = ReachableFaults.PickFields(width, Fields, words);
        var origin = LeastOrigin + (long)(words.Next() % OriginSpan);

        var parameters = FormParameters.None
            .WithChoice(ReachableFaults.Stored, ChainBits)
            .WithChoice(ReachableFaults.AcceptanceBy, ClauseBitMatch)
            .WithChoice(ReachableFaults.PendingFinallysIn, TableDescriptors)
            .WithNumber(ReachableFaults.ActivationBound, bound)
            .WithNumber(ReachableFaults.Named, FaultBits)
            .WithNumber(ReachableFaults.Handover, EmitsHandover(bound) ? 1 : 0)
            .WithNumber(Capacitated, FaultBits)
            .WithNumber(BitStep, Stepping(words.Next()))
            .WithNumber(BitOrigin, (long)(words.Next() % FaultBits))
            .WithNumber(TableOrigin, origin)
            .WithNumber(Clauses, clauses)
            .WithNumber(DescriptorWidth, width)
            .WithNumber(ReceiverAt, fields[0])
            .WithNumber(SlotFold, unchecked((long)(words.Next() | 1UL)))
            .WithNumber(TableLocations, origin + clauses * (long)width);

        parameters = ReachableFaults.Recording(chains, parameters);
        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters);
    }

    public IReadOnlyDictionary<ENodeOp, int> CostOf(FormParameters parameters)
    {
        return new Dictionary<ENodeOp, int>
        {
            [ENodeOp.RaiseIf] = RaiseCost + ContinuesCost + LandCost,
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
        return (int)parameters.Number(Capacitated);
    }

    public long GetCarrier(int name, FormParameters parameters)
    {
        var chains = ReachableFaults.ChainsOf(parameters);
        chains.AssertName(name, "the fault raised");

        var carried = 0L;
        foreach (var named in chains.Chain(name)) carried |= Bit(named, parameters);

        return carried;
    }

    public long Accepting(MeaningOp receiver, FormParameters parameters)
    {
        var accepted = ReachableFaults.Accepted(receiver, Name);

        return accepted == FaultChains.Everything ? -1L : Bit(accepted, parameters);
    }

    public bool Accepts(int name, MeaningOp receiver, FormParameters parameters)
    {
        return (GetCarrier(name, parameters) & Accepting(receiver, parameters)) != 0;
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
            if (receiver.Named >= parameters.Number(Clauses))
                throw new EmissionException(
                    $"The Faults form '{Name}' holds {parameters.Number(Clauses)} descriptors but this build names a "
                    + $"receiver {receiver.Named}. The table is too narrow for this build.");

            // The drive passes the position of a pending run directly and the region needs no descriptor.
            if (receiver.PendingRun is not null) continue;

            target.Call(
                reachable[FaultRoutines.Record],
                [
                    target.Constant(Word, Slotted(receiver.Named, parameters)),
                    target.Constant(Word, receiver.At)
                ]);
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
        target.Call(reachable[FaultRoutines.Continue], [target.Constant(Word, Slotted(receiver?.Named, parameters))]);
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

    private static int Bits(int positions)
    {
        var bits = 0;
        while (1L << bits < positions) bits++;

        return bits;
    }

    private static long Slotted(long? receiver, FormParameters parameters)
    {
        if (receiver is not { } named) return -1L;

        ReachableFaults.AssertPosition(named, "the receiver a fault reaches", Name);

        return unchecked(named * parameters.Number(SlotFold)) & (parameters.Number(Clauses) - 1);
    }

    private static long Bit(int name, FormParameters parameters)
    {
        var held = parameters.Number(Capacitated);
        var position = (name * parameters.Number(BitStep) + parameters.Number(BitOrigin)) % held;

        return 1L << (int)position;
    }

    private static long Stepping(ulong chosen)
    {
        var step = (long)(chosen % FaultBits) | 1;
        while (step % 3 == 0 || step % 7 == 0) step = step % FaultBits + 1;

        return step;
    }
}
