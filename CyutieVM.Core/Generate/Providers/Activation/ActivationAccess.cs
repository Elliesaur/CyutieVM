using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Activation;

/// <summary>Provides access to the records of the chosen Activation form from a form above it.</summary>
internal sealed class ActivationAccess
{
    public ActivationAccess(IReadOnlyList<ApiMethod> records, IReadOnlyList<ApiMethod> locations)
    {
        Records = records;
        Locations = locations;
    }

    /// <summary>Gets the seven routines of the family.</summary>
    public IReadOnlyList<ApiMethod> Records { get; }

    /// <summary>Gets the Store form's two routines with the read first.</summary>
    public IReadOnlyList<ApiMethod> Locations { get; }

    public static ActivationAccess Of(EngineBuild build)
    {
        return new ActivationAccess(Activations.Records(build), Activations.Locations(build));
    }

    public void WritePassInput(IEngineTarget target, MeaningValue named, MeaningValue at, MeaningValue word)
    {
        target.Call(
            Records[ActivationRoutines.PassInput],
            [
                named,
                at,
                Activations.Stored(
                    target,
                    Locations,
                    word,
                    Records[ActivationRoutines.PassInput],
                    Activations.Site(target, named, at)),
                named
            ]);
    }

    public void WritePassStoredInput(IEngineTarget target, MeaningValue named, MeaningValue at, MeaningValue carried)
    {
        target.Call(Records[ActivationRoutines.PassInput], [named, at, carried, named]);
    }

    public void WritePassResult(IEngineTarget target, MeaningValue result)
    {
        var named = target.Constant(Activations.Word, 0);
        target.Call(
            Records[ActivationRoutines.SetResult],
            [
                Activations.Stored(
                    target, Locations, result, Records[ActivationRoutines.SetResult], Activations.Site(target, named)),
                named
            ]);
    }
}
