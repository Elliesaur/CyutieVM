using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Places every stored value and writes the reads and writes of it.</summary>
internal interface IStoreForm : IFormProvider
{
    /// <summary>Returns how many locations this form has for one lifetime class.</summary>
    int Bound(LifetimeClass lifetime, FormParameters parameters);

    /// <summary>Returns how many locations a form above this one keeps its own value in.</summary>
    int Roles(FormParameters parameters);

    IReadOnlyDictionary<MeaningValue, ValuePlacement> Place(PlacementRequest request, FormParameters parameters);

    MeaningValue WriteRead(
        ApiMethod reads, ValuePlacement from, IEngineTarget target, FormParameters parameters);

    void WriteWrite(
        ApiMethod writes,
        MeaningValue word,
        ValuePlacement to,
        IEngineTarget target,
        FormParameters parameters);

    /// <summary>Writes a value the compiler has already related into the location a placement names.</summary>
    void WriteLive(
        FormDescription description,
        ApiState held,
        MeaningValue related,
        ValuePlacement to,
        IEngineTarget target,
        FormParameters parameters);

    /// <summary>Returns the storage that the location of one class at one position is in.</summary>
    int StorageOf(LifetimeClass lifetime, ulong position, FormParameters parameters);

    /// <summary>Returns which of the <c>holds-a-related-word</c> arrays the cells of one class are in.</summary>
    int? ArrayOf(LifetimeClass lifetime, FormParameters parameters);

    /// <summary>Writes a run of related values into the locations a run of placements names.</summary>
    void WriteLiveRun(
        FormDescription description,
        ApiState held,
        IReadOnlyList<long> related,
        IReadOnlyList<ValuePlacement> to,
        IEngineTarget target,
        FormParameters parameters);
}
