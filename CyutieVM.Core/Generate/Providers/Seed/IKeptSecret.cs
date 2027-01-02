using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Seed;

/// <summary>What an engine keeps of the recovered seed and how it derives a word from that.</summary>
internal interface IKeptSecret
{
    void WriteKept(IEngineTarget target, MeaningValue seed);

    MeaningValue WriteWord(IEngineTarget target, MeaningValue domain, MeaningValue ordinal);
}
