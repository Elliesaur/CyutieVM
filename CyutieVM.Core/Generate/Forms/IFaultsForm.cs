using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Masked;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Faults;
using CyutieVM.Core.Generate.Providers;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Writes fault raising, receiving and cleanup.</summary>
internal interface IFaultsForm : IFormProvider
{
    /// <summary>Gets this form's name for how a fault is represented.</summary>
    string Carrier { get; }

    /// <summary>Determines whether this form passes a fault outward at a given bound.</summary>
    bool EmitsHandover(int bound);

    /// <summary>Returns how many faults this form can distinguish.</summary>
    int Capacity(FormParameters parameters);

    long GetCarrier(int name, FormParameters parameters);

    /// <summary>Returns the value a receiver uses to declare what it accepts.</summary>
    long Accepting(MeaningOp receiver, FormParameters parameters);

    bool Accepts(int name, MeaningOp receiver, FormParameters parameters);

    /// <summary>
    ///     Writes the taking of a fault with a carrier for the walk of the nesting to deliver. The masks start from a
    ///     value of two words.
    /// </summary>
    void WriteRaise(
        IReadOnlyList<ApiMethod> reachable,
        MeaningValue carrier,
        MeaningValue fault,
        IEngineTarget target,
        FormParameters parameters,
        Func<MeaningValue, MaskedArithmetic?> masks);

    /// <summary>Writes the program regions for a form whose own walk finds them.</summary>
    void WriteAll(
        IReadOnlyList<ApiMethod> reachable,
        IReadOnlyList<CatchReceiver> receivers,
        IEngineTarget target,
        FormParameters parameters);

    /// <summary>Writes a read of the carrier the fault that reached this activation was raised under.</summary>
    MeaningValue WriteInFlight(
        IReadOnlyList<ApiMethod> reachable,
        IEngineTarget target,
        FormParameters parameters);

    /// <summary>Writes a read of the value naming the object of the fault that reached this activation.</summary>
    MeaningValue WriteLiveInFlight(
        IReadOnlyList<ApiMethod> reachable,
        IEngineTarget target,
        FormParameters parameters,
        Func<MeaningValue, MaskedArithmetic?> masks);

    /// <summary>
    ///     Writes the test of whether a receiver that declares what it accepts takes the fault with a carrier.
    /// </summary>
    MeaningValue WriteAccepts(
        IReadOnlyList<ApiMethod> reachable,
        MeaningValue accepting,
        MeaningValue carrier,
        IEngineTarget target,
        FormParameters parameters,
        Func<MeaningValue, MaskedArithmetic?> masks);

    /// <summary>Writes the cleanup of one discarded activation from a given position.</summary>
    void WriteClear(
        IReadOnlyList<ApiMethod> reachable,
        long at,
        IEngineTarget target,
        FormParameters parameters);

    /// <summary>Writes how a fault in flight continues to a receiver or leaves the activation.</summary>
    void WriteCarriesOn(
        IReadOnlyList<ApiMethod> reachable,
        CatchReceiver? receiver,
        IEngineTarget target,
        FormParameters parameters);

    /// <summary>Writes a read of whether a fault is unwinding the activation nesting.</summary>
    MeaningValue WriteUnwinding(
        IReadOnlyList<ApiMethod> reachable,
        IEngineTarget target,
        FormParameters parameters);

    /// <summary>
    ///     Returns where a written engine keeps whether a fault walks. It is all ones or zero. A filter sets it aside.
    /// </summary>
    IKeptWord FlagOf(IEngineTarget target, FormParameters parameters)
    {
        return new PlainWord(ReachableFaults.StateOf(target, ReachableFaults.WalkingLocation));
    }

    /// <summary>Writes the exit of a fault that no receiver took.</summary>
    void WriteLeave(
        IReadOnlyList<ApiMethod> reachable,
        IEngineTarget target,
        FormParameters parameters);

    /// <summary>Returns the constant that the host knows every carrier under.</summary>
    long HostSeal(FormParameters parameters)
    {
        return 0;
    }

    /// <summary>Writes the code for a carrier from the host. Returns <c>null</c> if it comes without one.</summary>
    MeaningValue? WriteCode(IEngineTarget target, FormParameters parameters)
    {
        return null;
    }
}
