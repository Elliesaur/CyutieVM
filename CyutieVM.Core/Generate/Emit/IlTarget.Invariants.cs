namespace CyutieVM.Core.Generate.Emit;

internal sealed partial class IlTarget
{
    public EngineInvariants Invariants(ApiState? lower, ApiState? upper)
    {
        var offered = new EngineInvariants(HousingType);
        if (_isolation is not null) return offered;

        if (lower is not null && upper is not null && _holds.Contains(lower) && _holds.Contains(upper))
            offered.AtMost(Holding(lower), Holding(upper));

        return offered;
    }

    private EngineField Holding(ApiState state)
    {
        return _homed.TryGetValue(state, out var housed)
            ? new EngineField(housed, true)
            : new EngineField(FieldFor(state), false);
    }
}
