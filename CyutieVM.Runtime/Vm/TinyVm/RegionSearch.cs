namespace CyutieVM.Core.Vm.TinyVm;

internal static class RegionSearch
{
    /// <summary>
    ///     Returns the index of the last region starting at or before a position. The starts must be ascending.
    /// </summary>
    internal static int Find(int[] starts, int position)
    {
        var low = 0;
        var high = starts.Length - 1;
        while (low < high)
        {
            var middle = (low + high + 1) >> 1;
            if (starts[middle] <= position) low = middle;
            else high = middle - 1;
        }

        return low;
    }
}
