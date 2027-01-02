using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Activation;

/// <summary>Decides where the fields of a record are.</summary>
internal interface IRecordLayout
{
    /// <summary>Writes the routine that returns where a field of a record is.</summary>
    void WriteField(IEngineTarget target, ApiMethod field);

    /// <summary>Writes where a new record starts from where the one before it ends.</summary>
    MeaningValue WriteStart(IEngineTarget target, MeaningValue end);

    /// <summary>Writes what a new record needs before its first field is stored.</summary>
    void WriteLayout(IEngineTarget target, MeaningValue record, MeaningValue size);
}
