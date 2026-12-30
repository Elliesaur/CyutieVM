using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Writes invocations of parts of a program and their returns.</summary>
internal interface IActivationForm : IFormProvider
{
    bool EmitsPreservation(int bound);

    RunningRecord RunningRecordOf(FormParameters parameters);

    /// <summary>Returns how many locations one activation of a program occupies.</summary>
    int ExtentOf(MeaningProgram program, FormParameters parameters);

    /// <summary>Returns how many values that live for one activation a record of this form holds.</summary>
    int LiveValues(FormParameters parameters);

    void WriteInvoke(
        IReadOnlyList<ApiMethod> records,
        IReadOnlyList<ApiMethod> locations,
        MeaningOp invocation,
        int extent,
        int pointed,
        MeaningValue returnTo,
        MeaningValue named,
        IEngineTarget target,
        FormParameters parameters);

    /// <summary>Writes a read of one input of the running activation.</summary>
    MeaningValue WriteTake(
        ApiMethod takes,
        IReadOnlyList<ApiMethod> locations,
        long named,
        int position,
        IEngineTarget target,
        FormParameters parameters);

    void WriteReturn(
        IReadOnlyList<ApiMethod> records,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue? result,
        MeaningValue named,
        IEngineTarget target,
        FormParameters parameters);

    /// <summary>Writes a read of the result of the activation that has just returned.</summary>
    MeaningValue WriteResult(
        ApiMethod takesResult,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue returnTo,
        IEngineTarget target,
        FormParameters parameters);

    /// <summary>Writes a read of the value of one local of the running activation.</summary>
    MeaningValue WriteLive(
        ApiMethod holds,
        IReadOnlyList<ApiMethod> locations,
        int at,
        long site,
        IEngineTarget target,
        FormParameters parameters);

    /// <summary>Writes a store of a value into one local of the running activation.</summary>
    void WriteHolds(
        ApiMethod keeps,
        IReadOnlyList<ApiMethod> locations,
        int at,
        long site,
        MeaningValue word,
        IEngineTarget target,
        FormParameters parameters);

    /// <summary>Writes the address of one position of the run the running activation points into.</summary>
    MeaningValue WriteAddressed(
        ApiMethod addresses, int at, IEngineTarget target, FormParameters parameters);
}
