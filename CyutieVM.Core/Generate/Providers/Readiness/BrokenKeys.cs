using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Readiness;

/// <summary>Keeps every key in two halves that are drawn in each run. A used key leaves two equal halves.</summary>
internal sealed class BrokenKeys : IKeptKeys
{
    private static readonly MeaningType Word = Stagings.Word;

    private readonly ApiState _first;
    private readonly ApiState _second;
    private readonly WordMixer _mixer;

    public BrokenKeys(ApiState first, ApiState second, WordMixer mixer)
    {
        _first = first;
        _second = second;
        _mixer = mixer;
    }

    public MeaningValue Read(IEngineTarget target, MeaningValue part)
    {
        return target.Compute(
            MeaningEffect.Xor, Word, [target.Read(_first, part), target.Read(_second, part)]);
    }

    // The place of the stack differs from run to run.
    public void Write(IEngineTarget target, MeaningValue part, MeaningValue key)
    {
        var drawn = _mixer.WriteMix(target, target.Read(_second, part), target.FrameWord());
        target.Write(_second, drawn, part);
        target.Write(_first, target.Compute(MeaningEffect.Xor, Word, [key, drawn]), part);
    }

    public void Use(IEngineTarget target, MeaningValue part, MeaningValue key)
    {
        Write(target, part, target.Constant(Word, Stagings.NoKey));
    }
}
