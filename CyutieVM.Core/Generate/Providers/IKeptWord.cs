using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers;

/// <summary>A place where an engine keeps one word between two steps.</summary>
internal interface IKeptWord
{
    MeaningValue Read(IEngineTarget target);

    void Write(IEngineTarget target, MeaningValue word);
}
