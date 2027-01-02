using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Activation;

/// <summary>Keeps the fields of a record in order and the records right behind each other.</summary>
internal sealed class StraightLayout : IRecordLayout
{
    public void WriteField(IEngineTarget target, ApiMethod field)
    {
        var (record, word) = target.Begin(field);
        target.Return(WordMasks.Sum(target, record, word));
        target.End();
    }

    public MeaningValue WriteStart(IEngineTarget target, MeaningValue end)
    {
        return end;
    }

    public void WriteLayout(IEngineTarget target, MeaningValue record, MeaningValue size)
    {
    }
}
