using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;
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

    /// <summary>Writes the taking of a fault for the walk of the nesting to deliver.</summary>
    void WriteRaise(
        IReadOnlyList<ApiMethod> reachable,
        int name,
        MeaningValue fault,
        IEngineTarget target,
        FormParameters parameters);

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
        FormParameters parameters);

    /// <summary>Writes the test of whether a receiver accepts the fault that reached it.</summary>
    MeaningValue WriteAccepts(
        IReadOnlyList<ApiMethod> reachable,
        MeaningOp receiver,
        MeaningValue carrier,
        IEngineTarget target,
        FormParameters parameters);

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

    /// <summary>Writes the exit of a fault that no receiver took.</summary>
    void WriteLeave(
        IReadOnlyList<ApiMethod> reachable,
        IEngineTarget target,
        FormParameters parameters);

    /// <summary>Writes the arrival of a host owned fault object under a given carrier.</summary>
    void WriteCrossed(
        IReadOnlyList<ApiMethod> reachable,
        MeaningValue fault,
        MeaningValue carrier,
        IEngineTarget target,
        FormParameters parameters);
}
