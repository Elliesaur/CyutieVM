using CyutieVM.Core.Vm.TinyVm;

namespace CyutieVM.Core.Vm.Heap;

/// <summary>Arms the next variant a host starts with a collected heap.</summary>
public static class HeapSetup
{
    /// <summary>Arms the next variant started with a collected heap.</summary>
    /// <param name="cells">How many cells the heap adds past the written layout's.</param>
    /// <param name="hostCall">The host call an allocation takes its run through.</param>
    /// <param name="saveBase">The first cell of the band a fault parks a state's registers in.</param>
    /// <param name="saveCells">How many cells that band holds.</param>
    /// <param name="lays">
    ///     Whether the variant leaves the heap's cells unwritten and the heap writes each run it allocates.
    /// </param>
    public static void PrepareHeap(int cells, int hostCall, int saveBase, int saveCells, bool lays)
    {
        ShapeHost.PendingHeap = new HeapCollector(cells, hostCall, saveBase, saveCells, lays);
    }
}
