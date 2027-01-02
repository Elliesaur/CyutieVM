using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Boundary;

/// <summary>Sends the parts of a request to the one host call.</summary>
internal interface IHostRequests
{
    /// <summary>Writes one part. The part after the last value makes the call and returns its result.</summary>
    MeaningValue Write(IEngineTarget target, long selector, int which, MeaningValue word);
}
