using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Boundary;
using CyutieVM.Core.Vm.Syscalls;

namespace CyutieVM.Core.Generate.Emit.Analysis;

/// <summary>Finds the values that decide what a program reads, allocates, raises or passes to the host.</summary>
internal sealed class SteeringValues
{
    /// <summary>The numbers below this are taken for an index or a count that is in range by design.</summary>
    private const long Bounded = 1L << 16;

    private const int FewestDropped = 48;

    /// <summary>The most operations the hash of one equality is made of.</summary>
    private const int LongestHash = 12;

    private readonly HashSet<MeaningValue> _steering = [];
    private readonly Dictionary<int, MeaningProgram> _byId;
    private readonly HashSet<int> _returned = [];
    private bool _changed;

    private SteeringValues(IReadOnlyList<MeaningProgram> programs)
    {
        _byId = programs.ToDictionary(program => program.Id);
    }

    /// <summary>Returns every such value. A value that reaches one only through memory is not among them.</summary>
    public static IReadOnlySet<MeaningValue> Of(IReadOnlyList<MeaningProgram> programs, IReadOnlySet<long> tags)
    {
        var values = new SteeringValues(programs);

        // A program that draws the value of the run only picks a path. A wrong number there changes no result.
        foreach (var program in programs.Where(program => program.Operations.Any(DrawsRunValue)))
        foreach (var operation in program.Operations)
            values.MarkAll(operation.Operands);

        do
        {
            values._changed = false;
            foreach (var program in programs) values.Walk(program);
        } while (values._changed);

        foreach (var program in programs) values.MarkFixed(program, tags);

        return values._steering;
    }

    // Walking from the end settles most of a program in one pass.
    private void Walk(MeaningProgram program)
    {
        var operations = program.Operations;
        for (var at = operations.Count - 1; at >= 0; at--)
        {
            var operation = operations[at];
            if (operation.Effect is MeaningEffect.Raise)
                foreach (var (_, condition, _) in operation.Control.Successors)
                    if (condition is not null)
                        Mark(condition);

            Visit(operation, program.Id);
        }
    }

    private void Visit(MeaningOp operation, int program)
    {
        if (Bounds(operation))
        {
            Mark(operation.Operands[1]);

            return;
        }

        switch (operation.Effect)
        {
            case MeaningEffect.Add or MeaningEffect.Subtract or MeaningEffect.Multiply or MeaningEffect.Divide
                or MeaningEffect.Remainder or MeaningEffect.And or MeaningEffect.Or or MeaningEffect.Xor
                or MeaningEffect.Complement or MeaningEffect.ShiftLeft or MeaningEffect.ShiftRight
                or MeaningEffect.Compare or MeaningEffect.Select or MeaningEffect.Convert:
                if (Steers(operation.Result)) MarkAll(operation.Operands);

                break;
            case MeaningEffect.Write when operation.Result is { } moved:
                if (Steers(moved)) MarkAll(operation.Operands);

                break;
            case MeaningEffect.Write:
                Mark(operation.Operands[0]);

                break;
            case MeaningEffect.Return:
                if (_returned.Contains(program)) MarkAll(operation.Operands);

                break;
            case MeaningEffect.Invoke when operation is { Callee: { } callee, EnteredBy: null }:
                Enter(operation, callee);

                break;
            default:
                MarkAll(operation.Operands);

                break;
        }
    }

    // An equality with a constant tests a state or a null through a hash. The constants of that hash are marked too.
    private void MarkFixed(MeaningProgram program, IReadOnlySet<long> tags)
    {
        Dictionary<MeaningValue, MeaningOp?> made = [];
        foreach (var operation in program.Operations)
        {
            if (operation.Result is { } result) made[result] = made.ContainsKey(result) ? null : operation;

            foreach (var operand in operation.Operands)
                if (IsConstant(operand) && tags.Contains(operand.Bits))
                    Mark(operand);
        }

        foreach (var operation in program.Operations)
            if (operation is
                {
                    Relation: MeaningRelation.Equal or MeaningRelation.NotEqual, Operands: [var left, var right]
                }
                && IsConstant(left) != IsConstant(right))
                MarkHash(IsConstant(left) ? left : right, IsConstant(left) ? right : left, made);
    }

    private void MarkHash(MeaningValue against, MeaningValue hashed, Dictionary<MeaningValue, MeaningOp?> made)
    {
        List<MeaningValue> constants = [against];
        Queue<MeaningValue> open = new([hashed]);
        for (var walked = 0; open.TryDequeue(out var value);)
        {
            if (IsConstant(value)) constants.Add(value);
            else if (walked < LongestHash && made.GetValueOrDefault(value) is { } from && Computes(from.Effect))
            {
                walked++;
                foreach (var operand in from.Operands) open.Enqueue(operand);
            }
        }

        foreach (var constant in constants) Mark(constant);
    }

    private static bool Computes(MeaningEffect effect)
    {
        return effect is MeaningEffect.Add or MeaningEffect.Subtract or MeaningEffect.Multiply or MeaningEffect.And
            or MeaningEffect.Or or MeaningEffect.Xor or MeaningEffect.Complement or MeaningEffect.ShiftLeft
            or MeaningEffect.ShiftRight or MeaningEffect.Convert;
    }

    private static bool DrawsRunValue(MeaningOp operation)
    {
        return operation is { HostCall: Boundaries.InitialisesOnce, Operands: [var asked, ..] }
               && IsConstant(asked) && asked.Bits == (long)TypeInitializerOp.Draw;
    }

    private static bool IsConstant(MeaningValue value)
    {
        return value.Lifetime is LifetimeClass.Constant;
    }

    // An index made this way stays in range whatever the first operand contains.
    private static bool Bounds(MeaningOp operation)
    {
        if (operation.ReadsSigned || operation.Operands.Count < 2
            || operation.Operands[1] is not { Lifetime: LifetimeClass.Constant, Bits: var by })
            return false;

        return operation.Effect switch
        {
            MeaningEffect.And or MeaningEffect.Remainder => by is > 0 and < Bounded,
            MeaningEffect.ShiftRight => by is >= FewestDropped and < 64,
            _ => false
        };
    }

    private void Enter(MeaningOp operation, int callee)
    {
        if (Steers(operation.Result) && _returned.Add(callee)) _changed = true;

        var parameters = _byId[callee].Parameters;
        for (var at = 0; at < operation.Operands.Count; at++)
            if (at >= parameters.Count || Steers(parameters[at]))
                Mark(operation.Operands[at]);
    }

    private bool Steers(MeaningValue? value)
    {
        return value is not null && _steering.Contains(value);
    }

    private void MarkAll(IReadOnlyList<MeaningValue> values)
    {
        foreach (var value in values) Mark(value);
    }

    private void Mark(MeaningValue value)
    {
        if (_steering.Add(value)) _changed = true;
    }
}
