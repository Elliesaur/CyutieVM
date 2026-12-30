using System.Globalization;
using System.Text;
using AsmResolver.DotNet;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Lift;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Select;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Diagnostics;

internal static class ProgramDump
{
    internal static void Write(
        string path,
        Instruction[] code,
        Instruction[]? spelled,
        IReadOnlyList<int> regions,
        IReadOnlyDictionary<MethodDefinition, int> methods,
        FusionPlan? fused = null,
        MeaningLiftTally? meaning = null)
    {
        if (spelled is not null && spelled.Length != code.Length)
            throw new ArgumentException(
                "The encoded stream must hold the same instructions in the same order as the semantic one.",
                nameof(spelled));

        Dictionary<int, int> regionAt = [];
        for (var i = 0; i < regions.Count; i++) regionAt[regions[i]] = i;

        Dictionary<int, List<string>> methodsAt = [];
        foreach (var (method, start) in methods)
        {
            if (!methodsAt.TryGetValue(start, out var names)) methodsAt[start] = names = [];
            names.Add(method.FullName);
        }

        HashSet<Opcode> distinct = [];
        foreach (var one in code) distinct.Add(one.Op);

        var text = new StringBuilder();
        text.Append(Decimal(code.Length))
            .Append(" instructions, ")
            .Append(Decimal(regions.Count))
            .Append(" regions, ")
            .Append(Decimal(methods.Count))
            .Append(" methods, ")
            .Append(Decimal(distinct.Count))
            .AppendLine(" distinct semantics");

        if (fused is { } plan)
        {
            text.Append("fused ").Append(Decimal(plan.Operations.Count)).Append(" of ")
                .Append(Decimal(plan.Census.Count)).Append(" runs counted and holding ")
                .Append(Decimal(plan.Reserved))
                .AppendLine(plan.Reserved == 1 ? " position back" : " positions back");
            var weighed = plan.Census
                .OrderByDescending(one => one.Count)
                .ThenBy(one => one.Name, StringComparer.Ordinal);
            foreach (var (name, count) in weighed)
            {
                var carried = plan.Operations.FirstOrDefault(one => one.Name == name);
                text.Append("  run ").Append(name).Append(' ').Append(Decimal(count))
                    .AppendLine(carried?.FusedRun is { } fusedRun
                        ? $", fused as {IdiomSpace.ReportName(fusedRun.Idiom)}"
                        : ", left as a run");
            }
        }

        if (meaning is { } lifted)
        {
            text.Append("meaning ").Append(Decimal(lifted.Lifted)).Append(" methods lifted, ")
                .Append(Decimal(lifted.Refused)).Append(" refused, ")
                .Append(Decimal(lifted.Operations)).Append(" operations, ")
                .Append(Decimal(lifted.Suspending)).AppendLine(" suspending");
            foreach (var (effect, count) in lifted.Effects.OrderByDescending(one => one.Value)
                         .ThenBy(one => one.Key.ToString(), StringComparer.Ordinal))
                text.Append("  effect ").Append(effect.ToString()).Append(' ')
                    .AppendLine(Decimal(count));

            foreach (var (reason, count) in lifted.Reasons.OrderByDescending(one => one.Value)
                         .ThenBy(one => one.Key, StringComparer.Ordinal))
                text.Append("  refused ").Append(Decimal(count)).Append(' ').AppendLine(reason);

            foreach (var (method, reason) in lifted.ClrMethods)
                text.Append("  kept ").Append(method).Append(": ").AppendLine(reason);

            if (EngineInstruments.ReadsUnwritten) WriteUnwritten(text, lifted);
            if (EngineInstruments.Traces) Current(text, lifted);
        }

        for (var at = 0; at < code.Length; at++)
        {
            if (methodsAt.TryGetValue(at, out var names))
                foreach (var name in names.Order(StringComparer.Ordinal))
                    text.Append("method ").AppendLine(name);

            if (regionAt.TryGetValue(at, out var region))
                text.Append("  region ").AppendLine(Decimal(region));

            var one = code[at];
            text.Append("    ")
                .Append(at.ToString("D6", CultureInfo.InvariantCulture))
                .Append("  ")
                .Append(one.Op.ToString());

            // The number after @ is the byte stored in the artifact.
            if (spelled is not null) text.Append('@').Append(Decimal((byte)spelled[at].Op));

            text.Append(' ').Append(FormatOperand(one.Dst));

            if (one.HasSrc) text.Append(", ").Append(FormatOperand(one.Src));

            text.AppendLine();
        }

        File.WriteAllText(path, text.ToString());
    }

    internal static string Beside(string path, string tag)
    {
        var directory = Path.GetDirectoryName(path);
        var named = Path.GetFileNameWithoutExtension(path) + "." + tag + Path.GetExtension(path);

        return string.IsNullOrEmpty(directory) ? named : Path.Combine(directory, named);
    }

    private static void WriteUnwritten(StringBuilder text, MeaningLiftTally lifted)
    {
        var programs = 0;
        var reads = 0;
        var named = new StringBuilder();
        foreach (var program in lifted.Programs)
        {
            var holes = UnwrittenReads.In(program);
            if (holes.Count == 0) continue;

            programs++;
            reads += holes.Count;
            named.Append("  program ").Append(Decimal(program.Id)).Append(' ')
                .Append(Decimal(holes.Count)).AppendLine(holes.Count == 1 ? " read" : " reads");
            foreach (var hole in holes) named.AppendLine(hole);
        }

        text.Append("unwritten ").Append(Decimal(reads)).Append(" reads over ")
            .Append(Decimal(programs)).AppendLine(programs == 1 ? " program" : " programs");
        text.Append(named);
    }

    private static void Current(StringBuilder text, MeaningLiftTally lifted)
    {
        foreach (var program in lifted.Programs)
        {
            text.Append("program ").Append(Decimal(program.Id))
                .Append(program.Named is { Length: > 0 } named ? $" {named}" : string.Empty)
                .Append(program.IsEntry ? ", entered by the host" : ", invoked")
                .Append(", ").Append(Decimal(program.Arguments)).Append(" arguments and ")
                .Append(Decimal(program.Shared)).Append(" shared words, ")
                .Append(Decimal(program.Regions.Count)).Append(" regions, blocks at ")
                .AppendLine(string.Join(" ", program.Blocks().Select(Decimal)));

            for (var at = 0; at < program.Operations.Count; at++)
            {
                var operation = program.Operations[at];
                text.Append("    ").Append(at.ToString("D5", CultureInfo.InvariantCulture))
                    .Append("  ").Append(operation.Effect.ToString());

                if (operation.Relation is { } relation) text.Append('.').Append(relation.ToString());

                if (operation.Result is { } result) text.Append(" -> ").Append(NameOf(result));

                foreach (var operand in operation.Operands) text.Append(' ').Append(NameOf(operand));

                if (operation.Callee is { } callee) text.Append(" calls ").Append(Decimal(callee));
                if (operation.HostCall is { } hostCall) text.Append(" crosses ").Append(hostCall);
                if (operation.EnclosingRegion is { } region) text.Append(" under ").Append(Decimal(region));
                foreach (var (target, condition, whenSet) in operation.Control.Successors)
                    text.Append(" goes ").Append(Decimal(target))
                        .Append(condition is null
                            ? " always"
                            : $" when {NameOf(condition)} is {(whenSet ? "set" : "clear")}");

                text.AppendLine();
            }
        }
    }

    private static string NameOf(MeaningValue value)
    {
        if (value.Lifetime is not LifetimeClass.Constant) return $"v{Decimal(value.Id)}";

        if (value.Addressed is { } at) return $"@{Decimal(at)}";

        if (value.Program is { } program) return $"p{Decimal(program)}";

        var bits = value.Bits.ToString(CultureInfo.InvariantCulture);

        return value.Pooled ? $"s#{bits}" : $"#{bits}";
    }

    private static string FormatOperand(Operand operand)
    {
        var indirect = operand.IsIndirect ? "*" : string.Empty;
        var offset = operand.Offset == 0
            ? string.Empty
            : "+" + Decimal(operand.Offset);

        return $"{operand.Kind}(r{Decimal(operand.Register)}{indirect}{offset},"
               + $"{operand.Immediate.Tag}:{operand.Immediate.RawBits().ToString(CultureInfo.InvariantCulture)})";
    }

    private static string Decimal(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }
}
