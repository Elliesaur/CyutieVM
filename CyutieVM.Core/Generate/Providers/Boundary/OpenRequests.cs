using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Boundary;

/// <summary>Passes the service, the place of a value and the value as they are.</summary>
internal sealed class OpenRequests : IHostRequests
{
    private readonly ApiMethod _entry;

    public OpenRequests(ApiMethod entry)
    {
        _entry = entry;
    }

    public MeaningValue Write(IEngineTarget target, long selector, int which, MeaningValue word)
    {
        return target.Call(
                   _entry,
                   [
                       target.Constant(Boundaries.Word, selector), target.Constant(Boundaries.Word, which), word
                   ])
               ?? throw new EmissionException("A service returns an integer and the entry returned none.");
    }
}
