using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers;

/// <summary>Keeps a word as it is in one location.</summary>
internal sealed class PlainWord : IKeptWord
{
    private readonly ApiState _held;

    public PlainWord(ApiState held)
    {
        _held = held;
    }

    public MeaningValue Read(IEngineTarget target)
    {
        return target.Read(_held);
    }

    public void Write(IEngineTarget target, MeaningValue word)
    {
        target.Write(_held, word);
    }
}
