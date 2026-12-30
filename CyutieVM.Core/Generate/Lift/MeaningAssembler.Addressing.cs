using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Lift;

internal sealed partial class MeaningAssembler
{
    private static AddressedSlots AddressedSlotsOf(LiftedMethod method)
    {
        Dictionary<int, int> reaches = [];
        foreach (var stretch in method.Stretches)
        {
            foreach (var node in stretch.Schedule)
            {
                var through = node.Op is ENodeOp.Load or ENodeOp.Store;
                var valued = Valued(node);
                for (var child = 0; child < valued; child++)
                {
                    if (through && child == 0) continue;

                    var read = NodeOf(stretch, node.Children[child]);
                    if (read.Op is ENodeOp.FrameAddr)
                        reaches.TryAdd(read.Aux, ReachabilityOf(method, read.Aux));
                }
            }

            foreach (var left in stretch.Leaves.Values)
                if (NodeOf(stretch, left) is { Op: ENodeOp.FrameAddr } leaving)
                    reaches.TryAdd(leaving.Aux, ReachabilityOf(method, leaving.Aux));
        }

        if (reaches.Count == 0) return AddressedSlots.None;

        // The run includes each access's displacement as well as the base. A callee's arithmetic then lands inside it.
        foreach (var stretch in method.Stretches)
        foreach (var node in stretch.Schedule)
        {
            if (node.Op is not (ENodeOp.Load or ENodeOp.Store) || node.Children.Length == 0) continue;

            var addressed = NodeOf(stretch, node.Children[0]);
            if (addressed.Op is not ENodeOp.FrameAddr) continue;
            if (!reaches.TryGetValue(addressed.Aux, out var reach)) continue;

            if (node.Aux < 0)
                throw new MeaningLiftRefusal(
                    "An access through a slot this method points at reaches below that slot. The run contains only "
                    + "that slot and the positions above it.");

            reaches[addressed.Aux] = Math.Max(reach, node.Aux);
        }

        var slots = AddressedSlots.Of(reaches);

        return slots.RunLength <= AddressableRun.Most
            ? slots
            : throw new MeaningLiftRefusal(
                $"This method points at {slots.RunLength} positions of its own storage but an activation holds "
                + $"{AddressableRun.Most} at most.");
    }

    private static int ReachabilityOf(LiftedMethod method, int slot)
    {
        return method.RegionCells.TryGetValue(slot, out var cells) ? cells - 1 : 0;
    }

    private MeaningValue Pointing(ENode node)
    {
        return _pointed.At(node.Aux) is { } at
            ? MeaningValue.Addressing(_next++, Word, at)
            : throw new MeaningLiftRefusal(
                "A frame address was passed out of a slot this method has no addressable position for.");
    }
}
