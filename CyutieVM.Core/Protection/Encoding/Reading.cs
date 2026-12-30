using CyutieVM.Core.Vm.TinyVm;

namespace CyutieVM.Core.Protection.Encoding;

/// <summary>The slot run that a container's values are encoded for.</summary>
internal sealed class Reading
{
    private static readonly Reading Unchanged = new(Key.UnresolvedSlot, 1);

    private readonly int _base;

    private readonly int _bodies;

    private Reading(int first, int bodies)
    {
        _base = first;
        _bodies = bodies < 1 ? 1 : bodies;
    }

    /// <summary>Gets the reading of a container whose values stay as compiled.</summary>
    internal static Reading Canonical => Unchanged;

    internal bool Resolves => _base >= 0;

    /// <summary>Gets the first slot of the run. Minus one means that nothing resolves.</summary>
    internal int First => _base;

    /// <summary>Gets the number of bodies that the regions are spread across.</summary>
    internal int Bodies => _bodies;

    internal static Reading ForVariant(int bodies)
    {
        return new Reading(0, bodies);
    }

    internal static Reading OnAVariant(int first, int bodies)
    {
        if (first < 0)
            throw new ArgumentOutOfRangeException(
                nameof(first), first, "A variant's run begins at a slot a shape can be built under.");

        return new Reading(first, bodies);
    }

    internal static Reading ForLevel(int first, int bodies)
    {
        if (first < 0)
            throw new ArgumentOutOfRangeException(
                nameof(first), first, "A level's run begins at a slot a body can be built under.");

        return new Reading(first, bodies);
    }

    internal int SlotOf(int region)
    {
        return _base < 0 ? Key.UnresolvedSlot : _base + Key.SlotForVariant(region, _bodies);
    }
}
