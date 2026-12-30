namespace CyutieVM.Core.Vm.TinyVm;

/// <summary>Binds one level's two host calls to the program below it and to the space they read.</summary>
internal sealed class LevelBinding
{
    private readonly Port _lowerPort;
    private readonly Materialiser _materialiser;
    private readonly long _origin;
    private readonly object?[] _cells;

    internal LevelBinding(Port below, Materialiser reading, long origin, object?[] space)
    {
        _lowerPort = below;
        _materialiser = reading;
        _origin = origin;
        _cells = space;
    }

    /// <summary>Serves this level's host call out of the table one level down.</summary>
    internal long Cross(Port outer, long[] arguments)
    {
        return DepthStack.Cross(
            _lowerPort, _origin, _cells[2] is long band ? band : 0, Space, arguments);
    }

    internal long Fetch(Port outer, long[] arguments)
    {
        var sharing = LevelRun.ThreadRun is { Regions: not null } run ? run.Materialiser : _materialiser;

        return DepthStack.Fetch(sharing, _origin, Space, arguments);
    }

    private Space Space => (Space)_cells[0]!;
}
