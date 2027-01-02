using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Generate.Providers.Control;

/// <summary>Keeps the next operation under a code that is used once. Each step moves on to the next code.</summary>
internal sealed class RollingCodeProvider : TurnedNameProvider
{
    public const string Name = "rolling-code";

    public override string Form => Name;

    protected override ulong Domain => 0x52_4F_4C_4C_43_4F_44_45UL;

    protected override FormParameters Extended(FormParameters parameters, WordStream words)
    {
        return WordMixer.Choose(parameters, words);
    }

    protected override IKeptWord DeclarePosition(
        IEngineTarget target, ApiState roles, FormParameters parameters)
    {
        return new RollingWord(target, new WordMixer(parameters), "nextUnderTheCode");
    }

    protected override IKeptWord KeptAt(
        IReadOnlyList<ApiMethod> position, ApiState roles, FormParameters parameters)
    {
        return new RoutinePosition(position);
    }
}
