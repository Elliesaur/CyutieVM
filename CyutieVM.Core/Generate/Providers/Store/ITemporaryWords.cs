using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Store;

/// <summary>A place where a Store form keeps temporaries.</summary>
internal interface ITemporaryWords
{
    /// <summary>Writes the rest of a routine that returns the word of one temporary of a run.</summary>
    void WriteRead(IEngineTarget target, MeaningValue position, long from, long to);

    /// <summary>Writes the rest of a routine that stores the word of one temporary of a run.</summary>
    void WriteWrite(IEngineTarget target, MeaningValue position, MeaningValue word, long from, long to);
}
