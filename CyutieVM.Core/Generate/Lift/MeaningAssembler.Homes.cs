using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Lift;

// Stops a slot kept in one home from being overwritten while the same run still reads a version of it.
internal sealed partial class MeaningAssembler
{
    private readonly List<List<Deferral>> _deferred = [];

    private void Deferring(int index, LiftedStretch stretch, Dictionary<ENode, MeaningValue> values)
    {
        HashSet<ENode> arriving = [];
        foreach (var eclass in stretch.Arrives.Values)
            arriving.Add(NodeOf(stretch, eclass));

        Dictionary<MeaningValue, int> holders = [];
        foreach (var held in values.Values)
            if (_homeValues.Contains(held))
                holders[held] = holders.GetValueOrDefault(held) + 1;

        HashSet<ENode> scheduled = [.. stretch.Schedule];
        foreach (var (value, eclass) in stretch.Leaves.OrderBy(pair => pair.Key.Id))
        {
            if (value.IsPhi || value.IsEntry || !_homed.Contains(value.Variable))
                continue;

            var node = NodeOf(stretch, eclass);
            if (arriving.Contains(node) || !values.TryGetValue(node, out var home) || holders.GetValueOrDefault(home) < 2)
                continue;

            if (_taken[index].Any(copy => copy.Source == home && copy.Node.Equals(node) && !scheduled.Contains(node)))
                throw new MeaningLiftRefusal(
                    "A node represents two slots of a run and one of them is stored in a home the run also reads. The "
                    + "copy between the two cannot exist where the node is never written.");

            var own = NewValue(LifetimeClass.Activation, home.Type);
            Retargeted(index, node, home, own);
            Postponed(index, scheduled, home);
            values[node] = own;
            _deferred[index].Add(new Deferral(own, home));
        }
    }

    private void Retargeted(int index, ENode node, MeaningValue home, MeaningValue own)
    {
        var copies = _taken[index];
        for (var at = 0; at < copies.Count; at++)
            if (copies[at].Node.Equals(node) && copies[at].Source == home)
                copies[at] = (node, copies[at].Destination, own);
    }

    private void Postponed(int index, HashSet<ENode> scheduled, MeaningValue home)
    {
        var copies = _taken[index];
        for (var at = copies.Count - 1; at >= 0; at--)
        {
            var (node, destination, source) = copies[at];
            if (destination != home) continue;

            if (!scheduled.Contains(node))
                throw new MeaningLiftRefusal(
                    "A node represents two slots of a run and one of them is stored in a home the run also reads. The "
                    + "copy into the home cannot exist where the node is never written.");

            copies.RemoveAt(at);
            _deferred[index].Add(new Deferral(source, home));
        }
    }

    private void Deferred(int index, LiftedStretch stretch, Dictionary<ENode, MeaningValue> values)
    {
        var floor = _start[index];
        foreach (var (own, home, arrived) in _deferred[index])
        {
            foreach (var eclass in ExitReads(stretch))
                if (values.TryGetValue(NodeOf(stretch, eclass), out var read) && read == home)
                    throw new MeaningLiftRefusal(
                        "A run ends by reading a home that it writes after the original read. It would read the "
                        + "overwritten version.");

            var made = -1;
            var after = floor;
            for (var at = _start[index]; at < _drafts.Count; at++)
            {
                var draft = _drafts[at];
                if (draft.Result == own)
                    made = at;

                if (draft.Operands.Contains(home) || draft.Edges.Any(edge => edge.Condition == home))
                    after = Math.Max(after, at + 1);
            }

            if (made < 0 && !arrived)
                continue;

            after = Math.Max(after, made + 1);
            Add(index, new Draft { Effect = MeaningEffect.Write, Operands = [own], Result = home });

            var copy = _drafts[^1];
            _drafts.RemoveAt(_drafts.Count - 1);
            _drafts.Insert(after, copy);
            floor = after + 1;
        }
    }

    // An arrived source is copied after the home's last read even if the run never computes it.
    private readonly record struct Deferral(MeaningValue Own, MeaningValue Home, bool Arrived = false);
}
