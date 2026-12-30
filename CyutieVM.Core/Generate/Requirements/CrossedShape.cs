using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Requirements;

/// <summary>Describes one host call and which of its arguments are host-owned values.</summary>
internal sealed class CrossedShape
{
    private readonly bool[] _carries;

    public CrossedShape(string named, bool returnsReference, IReadOnlyList<bool> carries, int run = 0)
    {
        if (named.Length == 0) throw new ArgumentException("A host call needs a name.", nameof(named));
        if (run < 0)
            throw new ArgumentOutOfRangeException(nameof(run), run, "A run cannot have a negative number of values.");

        Named = named;
        ReturnsHostObject = returnsReference;
        Run = run;
        _carries = [.. carries];
    }

    public string Named { get; }

    public bool ReturnsHostObject { get; }

    /// <summary>Gets how many values of a run the callee reads beyond the ones this host call declares.</summary>
    public int Run { get; }

    public IReadOnlyList<bool> ReferenceArguments => _carries;

    public int Words => _carries.Length + Run;

    public static CrossedShape Of(string named, MeaningOp hostCall)
    {
        if (hostCall.Effect is not (MeaningEffect.Cross or MeaningEffect.Suspend))
            throw new ArgumentException(
                $"A host call passes values and this operation is a {hostCall.Effect}.", nameof(hostCall));

        if (hostCall.HostObjectArguments is { } stated && stated.Count == hostCall.Operands.Count)
            return new CrossedShape(named, CallReturnsHostObject(hostCall), stated);

        var carries = new bool[hostCall.Operands.Count];
        for (var which = 0; which < carries.Length; which++)
            carries[which] = hostCall.Operands[which] is { Type.IsReference: true } or { Pooled: true };

        return new CrossedShape(named, CallReturnsHostObject(hostCall), carries);
    }

    public static bool CallReturnsHostObject(MeaningOp hostCall)
    {
        return hostCall.ReturnsHostValue ?? hostCall.Result is { Type.IsReference: true };
    }

    public override string ToString()
    {
        return Named;
    }
}
