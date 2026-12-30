using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit.Masked;

/// <summary>
///     The routines that compute the carries of masked sums. There are several to keep any one of them from seeing
///     every sum.
/// </summary>
internal sealed class CarryRoutines
{
    private const int Count = 8;

    private const string Named = "carriesMasked";

    private readonly IEngineTarget _target;
    private readonly ApiMethod[] _routines = new ApiMethod[Count];
    private int _next;

    private CarryRoutines(IEngineTarget target)
    {
        _target = target;
    }

    /// <summary>Writes the routines into a target that has no body open.</summary>
    public static CarryRoutines Write(IEngineTarget target)
    {
        var routines = new CarryRoutines(target);
        var word = WordMasks.Word;
        for (var at = 0; at < Count; at++)
        {
            var routine = target.DeclareRoutine(Named + at, word, [word, word, word, word, word]);
            var received = target.Begin(routine);
            target.Return(MaskedArithmetic.WriteCarry(
                target, received[0], received[1], received[2], received[3], received[4]));
            target.End();
            routines._routines[at] = routine;
        }

        return routines;
    }

    public MeaningValue Call(IReadOnlyList<MeaningValue> words)
    {
        return _target.Call(_routines[_next++ % Count], words)
               ?? throw new EmissionException("A routine for carries returned no value.");
    }
}
