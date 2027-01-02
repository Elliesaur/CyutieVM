using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Providers.Store;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Converts between meant values and the values locations store.</summary>
internal interface IMaskingForm : IFormProvider
{
    bool Covers(LifetimeClass lifetime, FormParameters parameters);

    /// <summary>Returns the slot and ordinal of each value that this form's relation is built over.</summary>
    IReadOnlyList<(long Slot, long Ordinal)> GetRelationValues(FormParameters parameters);

    /// <summary>
    ///     Returns the slots whose value may fold the run's value. What the build stored over these is masked again
    ///     when the run starts.
    /// </summary>
    IReadOnlyList<long> RunKeyedSlots(FormParameters parameters)
    {
        return [];
    }

    /// <summary>
    ///     Determines whether every location of one class is related over a slot that folds the run's value.
    /// </summary>
    bool RunKeys(LifetimeClass lifetime, FormParameters parameters)
    {
        return false;
    }

    /// <summary>Gets whether a temporary gets another mask each time it is read or written.</summary>
    bool Recoats => false;

    /// <summary>Returns how many values the entry writes besides the derived ones. A site reads them.</summary>
    int Hoists(FormParameters parameters)
    {
        return 0;
    }

    /// <summary>Writes the values the relation derives from the derived values alone in slot order.</summary>
    IReadOnlyList<MeaningValue> WriteHoisted(
        IEngineTarget target, IReadOnlyList<MeaningValue> derived, FormParameters parameters)
    {
        return [];
    }

    long Mask(long meant, ValuePlacement at, SeedWords words, FormParameters parameters);

    long Unmask(long stored, ValuePlacement at, SeedWords words, FormParameters parameters);

    /// <summary>Writes the masking of a meant value into the body the caller has open.</summary>
    MeaningValue WriteMasking(
        IEngineTarget target,
        DerivedWords derived,
        MeaningValue classWord,
        MeaningValue position,
        MeaningValue meant,
        FormParameters parameters,
        MeaningValue? turnedBy = null);

    /// <summary>Writes the masking of a value for a named class.</summary>
    MeaningValue WriteMaskingAs(
        IEngineTarget target,
        DerivedWords derived,
        LifetimeClass lifetime,
        MeaningValue position,
        MeaningValue meant,
        FormParameters parameters,
        MeaningValue? turnedBy = null)
    {
        return WriteMasking(
            target,
            derived,
            target.Constant(WordMasks.Word, StoredClasses.Ordinal(lifetime)),
            position,
            meant,
            parameters,
            turnedBy);
    }

    /// <summary>Writes the unmasking of a stored value into the body the caller has open.</summary>
    MeaningValue WriteUnmaskedValue(
        IEngineTarget target,
        DerivedWords derived,
        MeaningValue classWord,
        MeaningValue position,
        MeaningValue stored,
        FormParameters parameters,
        MeaningValue? turnedBy = null);

    /// <summary>Writes the unmasking of a value for a named class.</summary>
    MeaningValue WriteUnmaskedValueAs(
        IEngineTarget target,
        DerivedWords derived,
        LifetimeClass lifetime,
        MeaningValue position,
        MeaningValue stored,
        FormParameters parameters,
        MeaningValue? turnedBy = null)
    {
        return WriteUnmaskedValue(
            target,
            derived,
            target.Constant(WordMasks.Word, StoredClasses.Ordinal(lifetime)),
            position,
            stored,
            parameters,
            turnedBy);
    }
}
