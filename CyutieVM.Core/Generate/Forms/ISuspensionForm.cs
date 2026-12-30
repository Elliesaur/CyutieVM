using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Writes the suspension of an activation and its later resumption with its state intact.</summary>
internal interface ISuspensionForm : IFormProvider
{
    /// <summary>Gets this form's name for where suspended state lives.</summary>
    string State { get; }

    /// <summary>Gets this form's name for what a resumption refers to.</summary>
    string Named { get; }

    /// <summary>Returns how many activations this form can keep suspended at once.</summary>
    int Outstanding(FormParameters parameters);

    int CountValues(FormParameters parameters);

    int CountReferences(FormParameters parameters);

    /// <summary>Returns the name of the resumption of the suspension this form stores at one position.</summary>
    long Naming(long held, long position, FormParameters parameters);

    /// <summary>Returns the position of a suspension from the name of its resumption.</summary>
    long RecordIn(long name, FormParameters parameters);

    /// <summary>Writes the suspension of the running activation and returns the name of its resumption.</summary>
    MeaningValue WriteSuspend(
        IReadOnlyList<ApiMethod> resumable,
        MeaningValue position,
        IEngineTarget target,
        FormParameters parameters);

    /// <summary>Writes the passing of one value that a suspended activation stores.</summary>
    void WriteSave(
        IReadOnlyList<ApiMethod> resumable,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue resumption,
        int field,
        MeaningValue kept,
        IEngineTarget target,
        FormParameters parameters);

    MeaningValue WriteRecover(
        IReadOnlyList<ApiMethod> resumable,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue resumption,
        int field,
        MeaningType type,
        IEngineTarget target,
        FormParameters parameters);

    void WriteResume(
        IReadOnlyList<ApiMethod> resumable,
        MeaningValue resumption,
        IEngineTarget target,
        FormParameters parameters);

    /// <summary>Writes the release of a suspension's state. Nothing can resume it afterwards.</summary>
    void WriteGiveUp(
        IReadOnlyList<ApiMethod> resumable,
        MeaningValue resumption,
        IEngineTarget target,
        FormParameters parameters);

    /// <summary>Writes the handle through which the host resumes a suspended activation.</summary>
    MeaningValue WriteResumedThrough(
        IReadOnlyList<ApiMethod> resumable,
        MeaningValue resumption,
        IEngineTarget target,
        FormParameters parameters);

    /// <summary>Writes the handle through which the host reads a suspended activation's result.</summary>
    MeaningValue WriteCompletedThrough(
        IReadOnlyList<ApiMethod> resumable,
        MeaningValue resumption,
        IEngineTarget target,
        FormParameters parameters);
}
