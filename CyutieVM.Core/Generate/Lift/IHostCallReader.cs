using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Lift;

/// <summary>Reads facts about the callee of each numbered host call.</summary>
internal interface IHostCallReader
{
    string? NameOf(int hostCall);

    /// <summary>Determines whether one host call returns a value the host owns.</summary>
    bool ReturnsReference(int hostCall);

    /// <summary>Returns which arguments at one call site are host-owned values.</summary>
    IReadOnlyList<bool>? HostObjectFlags(int hostCall, IReadOnlyList<MeaningValue> operands);

    /// <summary>Returns the program entered by the stand-in for a host call or <c>null</c> if there is none.</summary>
    int? Entering(int hostCall);

    /// <summary>Determines whether the heap may be collected while a host call runs.</summary>
    bool Collects(int hostCall)
    {
        return false;
    }

    /// <summary>
    ///     Returns which arguments of a host call may refer to a location of the engine and whether its result may.
    /// </summary>
    (IReadOnlyList<bool>? Words, bool ReturnsHostObject)? GetLocationReferences(int hostCall)
    {
        return null;
    }
}
