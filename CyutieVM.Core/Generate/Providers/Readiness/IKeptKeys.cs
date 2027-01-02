using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Readiness;

/// <summary>The keys of the parts between the time they are given and the time they are used.</summary>
internal interface IKeptKeys
{
    /// <summary>Writes a read of the key of a part. It is zero for a part that was given none.</summary>
    MeaningValue Read(IEngineTarget target, MeaningValue part);

    void Write(IEngineTarget target, MeaningValue part, MeaningValue key);

    /// <summary>Writes what happens to a key when its part is opened.</summary>
    void Use(IEngineTarget target, MeaningValue part, MeaningValue key);
}
