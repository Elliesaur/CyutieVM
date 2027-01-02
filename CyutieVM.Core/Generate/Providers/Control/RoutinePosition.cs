using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Control;

/// <summary>Reaches the position through the two routines that every variant of an engine shares.</summary>
internal sealed class RoutinePosition : IKeptWord
{
    private readonly IReadOnlyList<ApiMethod> _position;

    public RoutinePosition(IReadOnlyList<ApiMethod> position)
    {
        _position = position;
    }

    public MeaningValue Read(IEngineTarget target)
    {
        return target.Call(_position[PositionRoutines.Current], [])
               ?? throw new EmissionException("A position is an integer and this routine returned none.");
    }

    public void Write(IEngineTarget target, MeaningValue position)
    {
        target.Call(_position[PositionRoutines.Land], [position]);
    }
}
