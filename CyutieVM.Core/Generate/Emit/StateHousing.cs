using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Describes where an engine's locations ended up compared with where the draw put them.</summary>
internal sealed class StateHousing
{
    public StateHousing(StateHome chosen, StateHome realised, string? reason, int moved, int left)
    {
        DrawHome = chosen;
        ActualHome = realised;
        Reason = reason;
        MovedCount = moved;
        StaticCount = left;
    }

    public StateHome DrawHome { get; }

    public StateHome ActualHome { get; }

    /// <summary>Gets why a chosen home was not realised or <c>null</c> if it was.</summary>
    public string? Reason { get; }

    /// <summary>Gets how many locations moved into the object.</summary>
    public int MovedCount { get; }

    /// <summary>Gets how many locations stayed in static fields.</summary>
    public int StaticCount { get; }

    /// <summary>Describes an engine that keeps every location in statics.</summary>
    public static StateHousing Static(StateHome chosen, string? reason, int left)
    {
        return new StateHousing(chosen, StateHome.Statics, reason, 0, left);
    }
}
