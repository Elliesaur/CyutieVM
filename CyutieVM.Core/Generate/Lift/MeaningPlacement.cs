using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Lift;

internal static class MeaningPlacement
{
    public static IReadOnlyDictionary<MeaningValue, ValuePlacement> Place(
        MeaningProgram program,
        FormDescription description,
        FormCatalog catalog,
        IReadOnlySet<MeaningValue>? pushed = null)
    {
        var chosen = description.Of(Requirement.Store);
        if (catalog.Find(Requirement.Store, chosen.Form) is not IStoreForm form)
            throw new MeaningLiftRefusal(
                $"No Store form implements this description's '{chosen.Form}'. Nothing places a value.");

        return form.Place(CreateRequest(program, pushed), chosen.Parameters);
    }

    public static PlacementRequest CreateRequest(MeaningProgram program, IReadOnlySet<MeaningValue>? pushed = null)
    {
        IReadOnlyList<MeaningValue> values = pushed is null
            ? program.Stored()
            : [.. program.Stored().Where(value => !pushed.Contains(value))];
        HashSet<MeaningValue> stated = [.. values];
        var live = Live(program, stated);
        Dictionary<MeaningValue, IReadOnlySet<MeaningValue>> interferes = [];
        Dictionary<MeaningValue, IReadOnlySet<int>> liveAt = [];
        foreach (var value in values)
        {
            interferes[value] = new HashSet<MeaningValue>();
            liveAt[value] = new HashSet<int>();
        }

        // Only values that just became live are paired with the rest. Other pairs were recorded at an earlier position.
        HashSet<MeaningValue> before = [];
        foreach (var (position, held) in live.Index())
        {
            var begun = held.Where(value => !before.Contains(value)).ToList();
            foreach (var value in held)
            {
                ((HashSet<int>)liveAt[value]).Add(position);
                if (begun.Count == 0) continue;

                var clashes = (HashSet<MeaningValue>)interferes[value];
                foreach (var other in before.Contains(value) ? begun : (IEnumerable<MeaningValue>)held)
                    if (other != value)
                        clashes.Add(other);
            }

            before = held;
        }

        return new PlacementRequest(program, values, interferes, liveAt);
    }

    private static HashSet<MeaningValue>[] Live(MeaningProgram program, HashSet<MeaningValue> stated)
    {
        var successors = Successors(program);
        var liveIn = new HashSet<MeaningValue>[program.Operations.Count];
        for (var position = 0; position < liveIn.Length; position++)
            liveIn[position] = [];

        bool moved;

        HashSet<MeaningValue> working = [];
        do
        {
            moved = false;
            for (var position = liveIn.Length - 1; position >= 0; position--)
            {
                var operation = program.Operations[position];
                working.Clear();
                foreach (var successor in successors[position])
                    working.UnionWith(liveIn[successor]);

                if (operation.Result is { } defined)
                    working.Remove(defined);

                foreach (var operand in operation.Operands)
                    if (stated.Contains(operand))
                        working.Add(operand);

                foreach (var (_, condition, _) in operation.Control.Successors)
                    if (condition is not null && stated.Contains(condition))
                        working.Add(condition);

                if (working.SetEquals(liveIn[position]))
                    continue;

                liveIn[position] = [.. working];
                moved = true;
            }
        }
        while (moved);

        var at = new HashSet<MeaningValue>[program.Operations.Count];
        for (var position = 0; position < at.Length; position++)
        {
            HashSet<MeaningValue> live = [.. liveIn[position]];
            foreach (var successor in successors[position])
                live.UnionWith(liveIn[successor]);

            // A defined value is live at its own operation because the write happens even if nothing reads it.
            if (program.Operations[position].Result is { } defined && stated.Contains(defined))
                live.Add(defined);

            at[position] = live;
        }

        return at;
    }

    private static List<int>[] Successors(MeaningProgram program)
    {
        var successors = new List<int>[program.Operations.Count];
        for (var position = 0; position < successors.Length; position++)
        {
            var operation = program.Operations[position];
            List<int> reached = [];
            foreach (var (target, _, _) in operation.Control.Successors)
                reached.Add(target);

            if (FallsThrough(operation) && position + 1 < successors.Length)
                reached.Add(position + 1);

            if (operation.Handler is { } handler)
                reached.Add(handler);

            successors[position] = reached;
        }

        return successors;
    }

    private static bool FallsThrough(MeaningOp operation)
    {
        if (operation.Effect is MeaningEffect.Return or MeaningEffect.Raise)
            return false;

        var successors = operation.Control.Successors;

        return successors.Count == 0 || successors[^1].Condition is not null;
    }
}
