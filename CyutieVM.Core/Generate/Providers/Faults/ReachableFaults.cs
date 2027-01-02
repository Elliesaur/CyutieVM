using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Faults;

/// <summary>Names what every Faults form publishes and the chains over which a fault is raised and accepted.</summary>
internal static class ReachableFaults
{
    /// <summary>The name under which raising, accepting and discharging a fault is published.</summary>
    public const string FaultReachable = "fault-reachable";

    public const string Stored = "fault-carried";

    public const string AcceptanceBy = "willingness-decided";

    public const string PendingFinallysIn = "obligations-recorded";

    /// <summary>The maximum activation nesting depth. It decides whether a fault is passed outward.</summary>
    public const string ActivationBound = "activation-bound";

    /// <summary>The number of faults this form distinguishes.</summary>
    public const string Named = "faults-named";

    /// <summary>The number of faults the programs of this build name. It sizes the form's table.</summary>
    public const string Chained = "chains-named";

    /// <summary>Whether a fault reaches the activation that entered the one raising it.</summary>
    public const string Handover = "hands-a-fault-outward";

    public const string RaisesRoutine = "faultRaises";

    public const string AcceptsRoutine = "faultAccepts";

    public const string ClearRoutine = "faultDischarges";

    public const string RecordsRoutine = "faultLays";

    public const string StoredRoutine = "faultStored";

    public const string InFlightRoutine = "faultHolding";

    public const string ContinuesRoutine = "faultCarriesOn";

    public const string UnwindingRoutine = "faultUnwinding";

    /// <summary>
    /// The name that every Faults form gives the location recording whether a fault is walking the nesting.
    /// </summary>
    public const string WalkingLocation = "faultWalking";

    public const string LeftRoutine = "faultLeft";

    /// <summary>The bound at which nothing is invoked and no fault is passed outward.</summary>
    public const int Alone = 1;

    private const string AboveIs = "fault-above-";

    public static MeaningType Word => WordMasks.Word;

    /// <summary>
    /// Returns the fault a receiver accepts. Throws if the receiver refers to two faults or to a value.
    /// </summary>
    public static int Accepted(MeaningOp receiver, string form)
    {
        if (receiver.Effect is not MeaningEffect.Accept)
            throw new EmissionException(
                $"The Faults form '{form}' declares what a receiver accepts but this operation is a "
                + $"{receiver.Effect}.");

        if (receiver.Operands.Count == 0) return FaultChains.Everything;

        if (receiver.Operands.Count > 1)
            throw new EmissionException(
                $"The Faults form '{form}' declares what a receiver accepts in one value and a clause names one type "
                + $"or none. This receiver names {receiver.Operands.Count} faults.");

        var named = receiver.Operands[0];

        return named.Lifetime is LifetimeClass.Constant
            ? (int)named.Bits
            : throw new EmissionException(
                $"The Faults form '{form}' reads what a receiver accepts from the constants it receives but this "
                + "receiver names a value that the program computes.");
    }

    public static FormParameters Recording(FaultChains chains, FormParameters parameters)
    {
        var recorded = parameters.WithNumber(Chained, chains.Count);
        for (var name = 0; name < chains.Count; name++)
            recorded = recorded.WithNumber(AboveIs + name, chains.Above(name));

        return recorded;
    }

    public static FaultChains ChainsOf(FormParameters parameters)
    {
        var count = (int)parameters.Number(Chained);
        var above = new int[count];
        for (var name = 0; name < count; name++) above[name] = (int)parameters.Number(AboveIs + name);

        return FaultChains.Over(above);
    }

    public static ApiState StateOf(IEngineTarget target, string name)
    {
        return target.States.FirstOrDefault(state => string.Equals(state.Name, name, StringComparison.Ordinal))
               ?? throw new EmissionException($"The Faults form declares no location named '{name}'.");
    }

    public static IReadOnlyList<ApiMethod> Records(EngineBuild build)
    {
        return Activations.Records(build);
    }

    public static ActivationAccess Access(EngineBuild build)
    {
        return ActivationAccess.Of(build);
    }

    public static IReadOnlyList<ApiMethod> Declared(IEngineTarget target)
    {
        return
        [
            target.DeclareRoutine(RaisesRoutine, null, [Word, MeaningType.Reference]),
            target.DeclareRoutine(AcceptsRoutine, Word, [Word, Word]),
            target.DeclareRoutine(ClearRoutine, null, [Word]),
            target.DeclareRoutine(RecordsRoutine, null, [Word, Word]),
            target.DeclareRoutine(StoredRoutine, Word, []),
            target.DeclareRoutine(InFlightRoutine, Word, []),
            target.DeclareRoutine(ContinuesRoutine, null, [Word]),
            target.DeclareRoutine(UnwindingRoutine, Word, []),
            target.DeclareRoutine(LeftRoutine, null, []),
            FaultInFlight.Declare(target)
        ];
    }

    public static void AssertPosition(long position, string what, string form)
    {
        if (position >= 0) return;

        throw new EmissionException(
            $"The Faults form '{form}' names {what} by a position but {position} is not a position.");
    }

    public static long[] PickFields(int width, int fields, WordStream words)
    {
        if (width < fields)
            throw new ArgumentException(
                $"A descriptor that reserves {width} positions has {fields} fields.", nameof(width));

        List<long> free = [];
        for (var position = 0; position < width; position++) free.Add(position);

        var chosen = new long[fields];
        for (var at = 0; at < fields; at++)
        {
            var taken = (int)(words.Next() % (ulong)free.Count);
            chosen[at] = free[taken];
            free.RemoveAt(taken);
        }

        return chosen;
    }

    internal static void WriteRaise(
        IReadOnlyList<ApiMethod> reachable,
        MeaningValue carrier,
        MeaningValue fault,
        IEngineTarget target,
        string form)
    {
        if (!fault.Type.IsReference)
            throw new EmissionException(
                $"The Faults form '{form}' raises a fault the host sees as a reference but this one is not.");

        target.Call(reachable[FaultRoutines.Raise], [carrier, fault]);
    }

    internal static MeaningValue WriteAccepts(
        IReadOnlyList<ApiMethod> reachable,
        MeaningValue carrier,
        IEngineTarget target,
        MeaningValue accepting)
    {
        return target.Call(reachable[FaultRoutines.Accepts], [carrier, accepting])
               ?? throw new EmissionException(
                   "A willingness is an integer and the routine that decides it returned nothing.");
    }
}
