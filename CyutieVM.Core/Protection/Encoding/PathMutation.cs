using CyutieVM.Core.Crypto.Watermark;

namespace CyutieVM.Core.Protection.Encoding;

/// <summary>How one call site passes the path value on.</summary>
internal sealed class PathMutation
{
    private const int MostSteps = 3;

    private const int MostShift = 47;

    private readonly PathStep[] _steps;

    private PathMutation(PathCombine combine, PathStep[] steps)
    {
        Combine = combine;
        _steps = steps;
    }

    public PathCombine Combine { get; }

    public IReadOnlyList<PathStep> Steps => _steps;

    public static PathMutation FromSite(KeySchedule keys, SiteId site)
    {
        var key = keys.PathKey(site);
        var combine = (PathCombine)(key[0] & 1);
        var count = 1 + key[1] % MostSteps;

        var steps = new PathStep[count];
        for (var i = 0; i < count; i++)
            steps[i] = new PathStep(
                (PathStepOp)(key[2 + i * 2] & 3),
                1 + key[3 + i * 2] % MostShift);

        return new PathMutation(combine, steps);
    }

    /// <summary>Folds the mask over one value.</summary>
    public long Mask(long value)
    {
        var folded = value;
        foreach (var step in _steps)
        {
            var shifted = unchecked(folded << step.Shift);
            folded = step.Op switch
            {
                PathStepOp.ShiftXor => folded ^ shifted,
                PathStepOp.ShiftOr => folded | shifted,
                PathStepOp.ShiftAdd => unchecked(folded + shifted),
                _ => folded & ~shifted
            };
        }

        return folded;
    }

    public long Operand(long from, long to)
    {
        return Combine == PathCombine.Add ? unchecked(to - from) : to ^ from;
    }

    public long CallSiteValue(long from, long to)
    {
        return Operand(from, to) ^ Mask(from);
    }

    /// <summary>Passes a value on exactly as the emitted call site does.</summary>
    public long Carry(long from, long written)
    {
        var operand = written ^ Mask(from);

        return Combine == PathCombine.Add ? unchecked(from + operand) : from ^ operand;
    }

    public static SiteId Site(int callerId, int calleeId, int ordinal)
    {
        return new SiteId(callerId, unchecked(calleeId * 397 + ordinal));
    }
}
