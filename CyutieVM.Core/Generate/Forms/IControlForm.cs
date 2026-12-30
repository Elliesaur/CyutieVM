using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Writes control transfers with this form's naming of destinations.</summary>
internal interface IControlForm : IFormProvider
{
    /// <summary>Writes control starting at one operation and whatever a redirection reads.</summary>
    void WriteStart(
        ApiMethod starts, long destination, ControlKeys keys, IEngineTarget target, FormParameters parameters);

    /// <summary>Writes control going to one operation from a redirected one.</summary>
    void WriteGoTo(
        ApiMethod goes,
        long from,
        long destination,
        ControlKeys keys,
        IEngineTarget target,
        FormParameters parameters);

    void WriteGoToWhen(
        ApiMethod goesWhen,
        MeaningValue condition,
        long from,
        long destination,
        ControlKeys keys,
        IEngineTarget target,
        FormParameters parameters);
}
