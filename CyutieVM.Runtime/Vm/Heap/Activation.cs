using CyutieVM.Core.Vm.TinyVm;

namespace CyutieVM.Core.Vm.Heap;

/// <summary>Stores what a collection reads of one run of a program at a level.</summary>
internal sealed class Activation
{
    internal readonly Space Space;

    internal readonly long Bias;

    internal readonly long Base;

    /// <summary>The first cell past the run's frame region.</summary>
    internal readonly long Limit;

    /// <summary>The registers parked at the latest host call. <c>null</c> outside a call.</summary>
    internal long[]? Registers;

    /// <summary>The top of the run's frames as recorded at that host call.</summary>
    internal long Top;

    /// <summary>A copy of the save band made when another run takes the band.</summary>
    internal long[]? SavedBand;

    internal Activation(Space space, long bias, long first, long limit)
    {
        Space = space;
        Bias = bias;
        Base = first;
        Limit = limit;
    }
}
