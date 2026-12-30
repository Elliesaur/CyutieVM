using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Describes which values of a host call are host objects and whether it returns one.</summary>
internal sealed class CrossedWords
{
    private readonly bool[] _carries;
    private readonly bool[] _pooled;

    private CrossedWords(bool[] carries, bool[] pooled, bool returnsReference)
    {
        _carries = carries;
        _pooled = pooled;
        ReturnsHostObject = returnsReference;
    }

    public bool ReturnsHostObject { get; }

    public IReadOnlyList<bool> HostObjectFlags => _carries;

    public static CrossedWords Of(MeaningOp hostCall)
    {
        if (hostCall.HostCall is not { } named)
            throw new ArgumentException(
                "A host call needs a callee and this operation has none.", nameof(hostCall));

        var shape = CrossedShape.Of(named, hostCall);
        var pooled = new bool[hostCall.Operands.Count];
        for (var which = 0; which < pooled.Length; which++)
            pooled[which] = hostCall.Operands[which] is
                { Lifetime: LifetimeClass.Constant, Program: null, Pooled: false } constant
                && constant.Bits != 0;

        return new CrossedWords([.. shape.ReferenceArguments], pooled, shape.ReturnsHostObject);
    }

    /// <summary>Returns why a service with the given shape cannot take this call or <see langword="null" />.</summary>
    public string? GetMismatchReason(CrossedShape shape)
    {
        var carries = shape.ReferenceArguments;
        if (_carries.Length < carries.Count || _carries.Length > shape.Words)
            return shape.Run == 0
                ? $"takes {carries.Count} values where this host call passes {_carries.Length}"
                : $"takes {carries.Count} values and a run of up to {shape.Run} more where this host call "
                  + $"passes {_carries.Length}";

        for (var which = 0; which < carries.Count; which++)
            if (carries[which] != _carries[which])
                return _carries[which]
                    ? $"declares its value {which} as a number where this host call passes a host object"
                    : $"declares its value {which} as a host object where this host call passes a number";

        // A nonzero constant refers to no host object unless it is one of the build's own strings.
        for (var which = 0; which < _carries.Length; which++)
            if (_carries[which] && _pooled[which])
                return $"has its word {which} as a host object but this host call passes a constant of this lowering "
                       + "that names nothing either side resolves";

        if (shape.ReturnsHostObject == ReturnsHostObject) return null;

        return ReturnsHostObject
            ? "returns a number where this host call returns a host object"
            : "returns a host object where this host call returns a number";
    }
}
