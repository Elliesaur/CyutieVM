using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.ExtentAndLifetime;

/// <summary>Names the arguments shared by the routines that allocate and free a run of the dynamic extent.</summary>
internal readonly struct ExtentRequest
{
    public ExtentRequest(IReadOnlyList<MeaningValue> arguments)
    {
        (Used, Size, Release, FreedAt, FreedSize) = arguments;
    }

    public MeaningValue Used { get; }

    /// <summary>Gets the size to allocate or free.</summary>
    public MeaningValue Size { get; }

    /// <summary>Gets the address to free. Zero means allocate.</summary>
    public MeaningValue Release { get; }

    /// <summary>Gets the address of the run freed last or zero.</summary>
    public MeaningValue FreedAt { get; }

    public MeaningValue FreedSize { get; }
}
