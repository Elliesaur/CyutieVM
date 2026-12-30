using System.Globalization;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Diagnostics;

/// <summary>Finds values in a program that are read on a path where nothing wrote them.</summary>
internal static class UnwrittenReads
{
    public static IReadOnlyList<string> In(MeaningProgram program)
    {
        if (program.Operations.Count == 0) return [];

        var reached = Reaching(program);
        var written = WrittenValues(program, reached);

        List<string> named = [];
        for (var at = 0; at < program.Operations.Count; at++)
        {
            if (written[at] is not { } holds) continue;

            var operation = program.Operations[at];
            foreach (var operand in operation.Operands)
                Name(named, holds, at, operation.Effect, operand);

            // Branch conditions are read after the operation runs. Its result counts as written there.
            HashSet<MeaningValue> known = [.. holds];
            if (operation.Result is { } result) known.Add(result);

            foreach (var (_, condition, _) in operation.Control.Successors)
                if (condition is not null)
                    Name(named, known, at, operation.Effect, condition);
        }

        return named;
    }

    private static void Name(
        List<string> named, HashSet<MeaningValue> written, int at, MeaningEffect effect, MeaningValue read)
    {
        if (read.Lifetime is LifetimeClass.Constant || written.Contains(read)) return;

        named.Add(
            $"    operation {at.ToString("D5", CultureInfo.InvariantCulture)} {effect} reads "
            + $"v{read.Id.ToString(CultureInfo.InvariantCulture)} but a path reaches it without writing that value");
    }

    private static (List<int> Takes, List<int> Faults)[] Reaching(MeaningProgram program)
    {
        var reaching = new (List<int> Takes, List<int> Faults)[program.Operations.Count];
        for (var at = 0; at < reaching.Length; at++) reaching[at] = ([], []);

        for (var at = 0; at < program.Operations.Count; at++)
        {
            var operation = program.Operations[at];
            foreach (var (target, _, _) in operation.Control.Successors)
                reaching[target].Takes.Add(at);

            if (FallsThrough(operation) && at + 1 < reaching.Length)
                reaching[at + 1].Takes.Add(at);

            if (operation.Handler is { } handler)
                reaching[handler].Faults.Add(at);
        }

        return reaching;
    }

    private static HashSet<MeaningValue>?[] WrittenValues(
        MeaningProgram program, (List<int> Takes, List<int> Faults)[] reaching)
    {
        var written = new HashSet<MeaningValue>?[program.Operations.Count];
        HashSet<MeaningValue> entry = [.. program.Parameters.Take(program.Arguments), .. program.Reaches];
        written[0] = [.. entry];

        bool moved;
        do
        {
            moved = false;
            for (var at = 0; at < written.Length; at++)
            {
                var holds = Holding(program, reaching[at], written, at == 0 ? entry : null);
                if (holds is null || (written[at] is { } already && already.SetEquals(holds)))
                    continue;

                written[at] = holds;
                moved = true;
            }
        }
        while (moved);

        return written;
    }

    private static HashSet<MeaningValue>? Holding(
        MeaningProgram program,
        (List<int> Takes, List<int> Faults) reaching,
        HashSet<MeaningValue>?[] written,
        HashSet<MeaningValue>? entered)
    {
        HashSet<MeaningValue>? holds = entered is null ? null : [.. entered];
        foreach (var from in reaching.Takes)
        {
            if (written[from] is not { } before) continue;

            HashSet<MeaningValue> after = [.. before];
            if (program.Operations[from].Result is { } result) after.Add(result);

            if (holds is null) holds = after;
            else holds.IntersectWith(after);
        }

        // A fault leaves its operation part way through. The result of that operation is unwritten on both sides of the
        // edge.
        foreach (var from in reaching.Faults)
        {
            if (written[from] is not { } before) continue;

            if (holds is null) holds = [.. before];
            else holds.IntersectWith(before);
        }

        return holds;
    }

    private static bool FallsThrough(MeaningOp operation)
    {
        if (operation.Effect is MeaningEffect.Return or MeaningEffect.Raise)
            return false;

        var successors = operation.Control.Successors;

        return successors.Count == 0 || successors[^1].Condition is not null;
    }
}
