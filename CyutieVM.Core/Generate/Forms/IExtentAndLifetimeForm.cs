using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Grants the extents of the lifetime classes and allocates runs of the dynamic class.</summary>
internal interface IExtentAndLifetimeForm : IFormProvider
{
    /// <summary>Returns this form's name for the extent one class lives in.</summary>
    string Extent(LifetimeClass lifetime, FormParameters parameters);

    /// <summary>Determines whether a class has an extent to itself.</summary>
    bool Separates(LifetimeClass lifetime, FormParameters parameters)
    {
        return false;
    }

    CellPlaces Places => CellPlaces.Fixed;

    /// <summary>Gets whether the grant allocates from its end.</summary>
    bool GrantsDownward => false;

    /// <summary>Returns how many locations one class contains.</summary>
    int Bound(LifetimeClass lifetime, FormParameters parameters);

    /// <summary>Returns how many positions of the dynamic class the grant allocates.</summary>
    long Granted(FormParameters parameters);

    /// <summary>Returns the start and size of the space left for a run outside the grant.</summary>
    (long From, long Locations) FreeOf(
        Requirement asking, LifetimeClass lifetime, FormDescription claimed, FormParameters parameters);

    long AddressOf(LifetimeClass lifetime, long position, FormParameters parameters);

    /// <summary>Writes an allocation in the dynamic class and returns where the run begins.</summary>
    MeaningValue WriteAllocate(
        ApiMethod grants, MeaningValue locations, IEngineTarget target, FormParameters parameters);

    /// <summary>Writes the release of a run of the dynamic class. Nothing may reach it afterwards.</summary>
    void WriteRelease(
        ApiMethod grants,
        MeaningValue allocated,
        MeaningValue locations,
        IEngineTarget target,
        FormParameters parameters);
}
