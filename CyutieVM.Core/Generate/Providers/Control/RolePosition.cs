using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Control;

/// <summary>Keeps the position in one location of the run that the store leaves to the forms above it.</summary>
internal sealed class RolePosition : IKeptWord
{
    private readonly ApiState _roles;
    private readonly long _at;

    public RolePosition(ApiState roles, long at)
    {
        _roles = roles;
        _at = at;
    }

    public MeaningValue Read(IEngineTarget target)
    {
        return target.Read(_roles, target.Constant(Redirections.Word, _at));
    }

    public void Write(IEngineTarget target, MeaningValue position)
    {
        target.Write(_roles, position, target.Constant(Redirections.Word, _at));
    }
}
