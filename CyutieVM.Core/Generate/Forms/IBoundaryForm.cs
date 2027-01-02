using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Generate.Providers;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Writes the host calls that values leave the engine through and the entry the host starts it at.</summary>
internal interface IBoundaryForm : IFormProvider
{
    /// <summary>Gets this form's name for the set of host calls it declares.</summary>
    string Crossed { get; }

    /// <summary>Gets this form's name for how a value is converted.</summary>
    string Converted { get; }

    /// <summary>Returns what seals the parts of a request or null if they are passed as they are.</summary>
    WordMixer? SealsOf(FormParameters parameters)
    {
        return null;
    }

    /// <summary>Gets whether the framework runs the host's side of a request.</summary>
    bool BorrowsHands => false;

    long CountHostObjects(FormParameters parameters);

    /// <summary>Returns the declared host calls with the shape each callee expects.</summary>
    IReadOnlyList<ApiMethod> Declaring(FormParameters parameters, RequirementSet set);

    string Names(string hostCall, FormParameters parameters, RequirementSet set);

    /// <summary>Returns the value the callee uses to distinguish one host call from another.</summary>
    long Selecting(string hostCall, FormParameters parameters, RequirementSet set);

    long GetHostObjectValue(long reference, FormParameters parameters);

    /// <summary>Returns the number the callee knows a represented host object by.</summary>
    long Stored(long carried, FormParameters parameters);

    bool IsHostObject(long carried, FormParameters parameters);

    /// <summary>Writes one host call and converts its declared values in both directions.</summary>
    MeaningValue? WriteCross(
        IReadOnlyList<ApiMethod> converters,
        IReadOnlyList<ApiMethod> services,
        MeaningOp hostCall,
        CrossedWords held,
        IEngineTarget target,
        FormParameters parameters,
        RequirementSet set);

    /// <summary>Writes the host's entry into the body a caller opened.</summary>
    void WriteEntry(
        ActivationAccess access,
        MeaningProgram entry,
        long named,
        int extent,
        IReadOnlyList<MeaningValue> received,
        IEngineTarget target,
        FormParameters parameters);
}
