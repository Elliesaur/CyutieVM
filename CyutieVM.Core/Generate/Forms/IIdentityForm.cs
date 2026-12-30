using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Decides the distinctions of the source language without storing names for them.</summary>
internal interface IIdentityForm : IFormProvider
{
    int CountHostObjects(FormParameters parameters);

    int CountTypes(FormParameters parameters);

    /// <summary>Returns the value this engine uses to represent one host object.</summary>
    long Holding(long reference, FormParameters parameters);

    /// <summary>Returns the host object of a value or zero.</summary>
    long HostObjectOf(long word, FormParameters parameters);

    bool IsHostObject(long word, FormParameters parameters);

    /// <summary>Returns the opaque key that distinguishes one type from another.</summary>
    long KeyOf(int type, FormParameters parameters);

    /// <summary>Returns the value an instance of one type stores for a type test to read.</summary>
    // Never zero: an array holds zero in the same place.
    long TagFor(int type, FormParameters parameters);

    /// <summary>Returns the offset in an instance's own run of that value.</summary>
    long TagAt(FormParameters parameters);

    /// <summary>Returns the offset of one dispatch target in an instance's own run.</summary>
    long SlotAt(int slot, int slots, FormParameters parameters);

    /// <summary>Returns how many locations an instance has before the fields its type declares.</summary>
    int Header(int slots, FormParameters parameters);

    /// <summary>Writes the test one operation requests. It yields all ones or zero.</summary>
    MeaningValue WriteDistinguish(
        IReadOnlyList<ApiMethod> distinguishes,
        MeaningOp question,
        IEngineTarget target,
        FormParameters parameters);
}
