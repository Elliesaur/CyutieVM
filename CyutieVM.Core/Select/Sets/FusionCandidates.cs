using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select.Sets;

internal static class FusionCandidates
{
    private const int WidestTerm = 12;

    private const int ShortestRun = 2;

    public static IReadOnlyList<FusedRun> From(
        IReadOnlyList<Instruction> code, IReadOnlySet<int> entered, FusionLimits limits)
    {
        var span = limits.MostInstructionsFused;
        if (span < ShortestRun) return [];

        Dictionary<string,
            (IReadOnlyList<Opcode> Run, Term Term, OperationGroup Group, int SourceAt, int Count)>
            found = new(StringComparer.Ordinal);

        for (var at = 0; at < code.Count; at++)
        for (var length = ShortestRun; length <= span && at + length <= code.Count; length++)
        {
            if (Enters(entered, at, length)) break;

            var run = new Instruction[length];
            for (var step = 0; step < length; step++) run[step] = code[at + step];

            if (Compose(run) is not { } composed) break;

            IReadOnlyList<Opcode> ops = [.. run.Select(one => one.Op)];
            var key = string.Join(",", ops) + "|" + composed.Term;

            found[key] = found.TryGetValue(key, out var seen)
                ? (seen.Run, seen.Term, seen.Group, seen.SourceAt, seen.Count + 1)
                : (ops, composed.Term, composed.Group, composed.SourceAt, 1);
        }

        // Ties are broken by key to make one program always create the same operations.
        var ranked = found
            .Where(one => one.Value.Count >= limits.FewestOccurrences)
            .Where(one => !Declared(one.Value.Run, one.Value.Term))
            .OrderByDescending(one => one.Value.Count * (one.Value.Run.Count - 1))
            .ThenBy(one => one.Key, StringComparer.Ordinal)
            .Take(IdiomSpace.CreatableCount)
            .ToList();

        var fusedRuns = new List<FusedRun>(ranked.Count);
        for (var at = 0; at < ranked.Count; at++)
        {
            var (run, term, group, sourceAt, _) = ranked[at].Value;
            fusedRuns.Add(Discovered(IdiomSpace.CreatedIdentity(at), run, term, group, sourceAt));
        }

        return fusedRuns;
    }

    private static (Term Term, OperationGroup Group, int SourceAt)? Compose(
        IReadOnlyList<Instruction> run)
    {
        if (run.Count < ShortestRun) return null;
        if (run[0].Dst is not { Kind: OperandKind.Register, IsIndirect: false } first) return null;

        var destination = first.Register;
        var value = Term.Reads(true);
        byte? source = null;
        var sourceAt = -1;
        var arithmetic = false;
        var moving = false;

        for (var step = 0; step < run.Count; step++)
        {
            var one = run[step];
            if (one.Dst.Kind != OperandKind.Register || one.Dst.IsIndirect) return null;
            if (one.Dst.Register != destination) return null;
            if (Isa.TargetOf(one) is not null) return null;

            var held = source;
            if (Step(one, destination, value, ref source) is not { } next) return null;
            if (next.Size > WidestTerm) return null;

            if (held is null && source is not null) sourceAt = step;

            value = next;
            arithmetic |= one.Op is Opcode.Add or Opcode.Multiply or Opcode.Negate;
            moving |= one.Op is Opcode.LeftShift or Opcode.RightShift;
        }

        if (arithmetic) return (value, OperationGroup.Arithmetic, sourceAt);

        return moving
            ? (value, OperationGroup.BitMovement, sourceAt)
            : (value, OperationGroup.Bitwise, sourceAt);
    }

    private static Term? Step(Instruction one, byte destination, Term value, ref byte? source)
    {
        switch (one.Op)
        {
            case Opcode.Not:
                return Term.Of(ENodeOp.Not, value);

            case Opcode.Move:
                return Word(one, destination, value, ref source);

            case Opcode.Complement:
                return Word(one, destination, value, ref source) is { } complemented
                    ? Term.Of(ENodeOp.Not, complemented)
                    : null;

            case Opcode.Negate:
                return Word(one, destination, value, ref source) is { } negated
                    ? Term.Of(ENodeOp.Add, Term.Of(ENodeOp.Not, negated), Term.Literal(1))
                    : null;

            case Opcode.Add: return Binary(ENodeOp.Add, one, destination, value, ref source);
            case Opcode.And: return Binary(ENodeOp.And, one, destination, value, ref source);
            case Opcode.Or: return Binary(ENodeOp.Or, one, destination, value, ref source);
            case Opcode.Xor: return Binary(ENodeOp.Xor, one, destination, value, ref source);
            case Opcode.Multiply: return Binary(ENodeOp.Mul, one, destination, value, ref source);
            case Opcode.LeftShift: return Binary(ENodeOp.Shl, one, destination, value, ref source);
            case Opcode.RightShift: return Binary(ENodeOp.Shr, one, destination, value, ref source);

            // Divisions are left out because a composed term cannot trap.
            default: return null;
        }
    }

    private static Term? Binary(
        ENodeOp op, Instruction one, byte destination, Term value, ref byte? source)
    {
        return Word(one, destination, value, ref source) is { } read
            ? Term.Of(op, value, read)
            : null;
    }

    private static Term? Word(Instruction one, byte destination, Term value, ref byte? source)
    {
        if (!one.HasSrc) return null;

        var operand = one.Src;
        if (operand.IsIndirect) return null;

        if (operand.Kind == OperandKind.Immediate)
            return operand.Immediate.Tag == ValueTag.I64
                ? Term.Literal(unchecked((ulong)operand.Immediate.RawBits()))
                : null;

        if (operand.Kind != OperandKind.Register) return null;
        if (operand.Register == destination) return value;

        if (source is { } already) return already == operand.Register ? Term.Reads(false) : null;

        source = operand.Register;

        return Term.Reads(false);
    }

    private static bool Declared(IReadOnlyList<Opcode> run, Term term)
    {
        var text = term.ToString();

        return FusedRun.Vocabulary.Any(
            one => one.Run.SequenceEqual(run) && one.Term.ToString() == text);
    }

    private static bool Enters(IReadOnlySet<int> entered, int at, int length)
    {
        for (var step = 1; step < length; step++)
            if (entered.Contains(at + step))
                return true;

        return false;
    }

    private static FusedRun Discovered(
        Opcode idiom, IReadOnlyList<Opcode> run, Term term, OperationGroup group, int sourceAt)
    {
        var text = term.ToString();

        return new FusedRun
        {
            Name = $"fused {string.Join("-", run).ToLowerInvariant()} {text}",
            Idiom = idiom,
            Run = run,
            Term = term,
            Build = term.Build,
            Apply = term.Apply,
            Group = group,
            SourceAt = sourceAt,

            // Runs with the same opcodes can compute different things because of their literals. The window is composed
            // again and its term compared.
            Constrains = window => Compose(window) is { } composed && composed.Term.ToString() == text
        };
    }
}
