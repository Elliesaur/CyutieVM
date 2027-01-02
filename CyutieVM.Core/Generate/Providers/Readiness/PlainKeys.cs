using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Readiness;

/// <summary>Keeps every key as it is for as long as the engine runs.</summary>
internal sealed class PlainKeys : IKeptKeys
{
    private readonly ApiState _keys;

    public PlainKeys(ApiState keys)
    {
        _keys = keys;
    }

    public MeaningValue Read(IEngineTarget target, MeaningValue part)
    {
        return target.Read(_keys, part);
    }

    public void Write(IEngineTarget target, MeaningValue part, MeaningValue key)
    {
        target.Write(_keys, key, part);
    }

    public void Use(IEngineTarget target, MeaningValue part, MeaningValue key)
    {
        Write(target, part, key);
    }
}
