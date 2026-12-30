using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Control;

/// <summary>Names what every Control form publishes and the routines a redirection is reached through.</summary>
internal static class Redirections
{
    /// <summary>The name under which a redirection to a named destination is published.</summary>
    public const string Redirectable = "redirectable";

    /// <summary>The name under which the one position threaded through the whole variant is published.</summary>
    public const string ThreadedPosition = "holds-a-position";

    /// <summary>
    /// The name under which the run containing the key of every slot is published. The entry fills it.
    /// </summary>
    public const string KeyRun = "holds-derived-keys";

    /// <summary>The name under which the routine that derives those keys is published. Each entry runs it.</summary>
    public const string OpensKeys = "opens-derived-keys";

    /// <summary>
    /// The name under which the Store form publishes the run that a form above keeps its own value in.
    /// </summary>
    public const string OwnValueRun = "holds-a-word";

    /// <summary>The number of locations of that run in which this form chose its own positions.</summary>
    public const string RoleCount = "roles-held";

    public const string ConditionBit = "condition-bit";

    public const string DestinationNamed = "destination-named";

    public const string ConditionReaches = "condition-reaches";

    public const string NextLocation = "next-held";

    public const string AtRoutine = "controlAt";

    public const string LandsRoutine = "landsAt";

    public const string StartsRoutine = "startsAt";

    public const string GoesRoutine = "goesTo";

    public const string GoesWhenRoutine = "goesToWhen";

    public const int ConditionBits = 64;

    public static MeaningType Word => WordMasks.Word;

    public static ApiMethod Landing(EngineBuild build)
    {
        return build.ApiOf(Requirement.Control).EntriesFor(ThreadedPosition)[PositionRoutines.Land];
    }

    /// <summary>Reads the run in which the chosen Store form keeps the values of a form above.</summary>
    public static ApiState Roles(EngineBuild build)
    {
        return build.ApiOf(Requirement.Store).StateFor(OwnValueRun);
    }

    public static IReadOnlyList<ApiMethod> Declared(IEngineTarget target)
    {
        return
        [
            target.DeclareRoutine(StartsRoutine, null, [Word]),
            target.DeclareRoutine(GoesRoutine, null, [Word]),
            target.DeclareRoutine(GoesWhenRoutine, null, [Word, Word])
        ];
    }

    /// <summary>Declares the two routines through which the one threaded position is read and written.</summary>
    public static IReadOnlyList<ApiMethod> DeclaredPosition(IEngineTarget target)
    {
        return
        [
            target.DeclareRoutine(AtRoutine, Word, []),
            target.DeclareRoutine(LandsRoutine, null, [Word])
        ];
    }

    /// <summary>Writes a value of all ones when a condition value has the bit a form reads set.</summary>
    public static MeaningValue WriteBitMask(
        IEngineTarget target, MeaningValue condition, FormParameters parameters)
    {
        return WordMasks.Both(
            target,
            WordMasks.AnyBitSet(target, condition),
            target.Constant(Word, 1L << (int)parameters.Number(ConditionBit)));
    }

    public static MeaningValue Derived(IEngineTarget target, DerivedKeys derives, ControlKeys keys)
    {
        return derives.Of(target, keys);
    }

    public static void AssertDestination(long destination, string form)
    {
        if (destination >= 0) return;

        throw new EmissionException(
            $"The Control form '{form}' names a destination by the position of an operation but {destination} is not "
            + "one.");
    }

    public static void AssertCondition(MeaningValue condition, string form)
    {
        if (Word.Accepts(condition.Type)) return;

        throw new EmissionException(
            $"The Control form '{form}' reads a condition as a whole value that is true when any bit is set. This "
            + "condition has another shape.");
    }
}
