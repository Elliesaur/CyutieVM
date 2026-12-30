using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Executed;

/// <summary>Describes which programs run as records and how a record is laid out.</summary>
internal static class ExecutedRecords
{
    /// <summary>The position of a record's kind.</summary>
    public const int Head = 0;

    private static readonly HashSet<MeaningEffect> ResultEffects =
    [
        MeaningEffect.Add, MeaningEffect.Subtract, MeaningEffect.Multiply, MeaningEffect.Divide,
        MeaningEffect.Remainder, MeaningEffect.And, MeaningEffect.Or, MeaningEffect.Xor, MeaningEffect.Complement,
        MeaningEffect.ShiftLeft, MeaningEffect.ShiftRight, MeaningEffect.Select, MeaningEffect.Convert,
        MeaningEffect.Compare, MeaningEffect.Read, MeaningEffect.Write, MeaningEffect.Return, MeaningEffect.Cross,
        MeaningEffect.Invoke, MeaningEffect.Raise, MeaningEffect.Allocate, MeaningEffect.Release,
        MeaningEffect.Distinguish, MeaningEffect.Ready, MeaningEffect.Resume, MeaningEffect.Accept,
        MeaningEffect.Enter, MeaningEffect.Leave, MeaningEffect.Hold, MeaningEffect.Suspend
    ];

    public static IReadOnlySet<int> Of(
        IReadOnlyList<MeaningProgram> programs,
        bool every,
        IReadOnlyCollection<int> sealedPrograms,
        IReadOnlySet<MeaningEffect> withheld)
    {
        HashSet<int> executed = [];
        foreach (var program in programs)
            if ((every || sealedPrograms.Contains(program.Id))
                && Executes(program)
                && !program.Operations.Any(operation => withheld.Contains(operation.Effect)))
                executed.Add(program.Id);

        return executed;
    }

    /// <summary>Returns how many constant class values the records and tables of the programs take.</summary>
    public static int WordsOf(IReadOnlyList<MeaningProgram> programs, IReadOnlySet<int> executed, bool turns)
    {
        Dictionary<int, int> widest = [];
        foreach (var program in programs)
        {
            if (!executed.Contains(program.Id)) continue;

            var words = TableWords(program.Operations.Count, Entered(program).Count)
                        + Enumerable.Range(0, program.Operations.Count).Sum(at => Length(program, at) + (turns ? 1 : 0));
            widest[program.Id] = Math.Max(widest.GetValueOrDefault(program.Id), words);
        }

        return widest.Values.Sum();
    }

    /// <summary>Returns the number of values in the table that finds one program's records.</summary>
    public static int TableWords(int positions, int entered)
    {
        var words = 2;
        while (words < 2 * positions || words < 2 * entered * entered) words *= 2;

        return words;
    }

    /// <summary>Returns whether every operation of one program is one a handler is written for.</summary>
    public static bool Executes(MeaningProgram program)
    {
        if (program.Operations.Count == 0 || program.Operations[^1].Effect is MeaningEffect.Invoke) return false;

        foreach (var operation in program.Operations)
            if (!Executes(program, operation))
                return false;

        return true;
    }

    /// <summary>Returns the operations that control reaches from outside the walk over their program.</summary>
    public static IReadOnlySet<int> Entered(MeaningProgram program)
    {
        HashSet<int> entered = [0];
        foreach (var region in program.Regions)
        {
            entered.Add(region.Receiver);
            if (region.Pending is { } owes) entered.Add(owes);
            if (region.Filter is { } filter) entered.Add(filter);
        }

        foreach (var operation in program.Operations)
            if (operation.Handler is { } handler)
                entered.Add(handler);

        return entered;
    }

    public static int Length(MeaningProgram program, int at)
    {
        return Length(program.Operations[at]) + (Resumed(program, at) is { } invocation ? ResumedLength(invocation) : 0);
    }

    /// <summary>Returns the number of values a record has for the invocation before it.</summary>
    public static int ResumedLength(MeaningOp invocation)
    {
        return ResultCost(invocation) + (2 * Conditions(invocation)) + invocation.Control.Successors.Count;
    }

    /// <summary>Returns the invocation that one operation resumes or <c>null</c>.</summary>
    public static MeaningOp? Resumed(MeaningProgram program, int at)
    {
        return at > 0 && program.Operations[at - 1].Effect is MeaningEffect.Invoke ? program.Operations[at - 1] : null;
    }

    /// <summary>Returns where a record keeps the class of the result of the invocation before it.</summary>
    public static int ResumedClass(MeaningOp operation)
    {
        return Length(operation);
    }

    /// <summary>Returns where a record keeps the value that finds the result of the invocation before it.</summary>
    public static int ResumedWord(MeaningOp operation)
    {
        return Length(operation) + 1;
    }

    /// <summary>
    /// Returns where a record keeps the class of one condition the invocation before it is redirected under.
    /// </summary>
    public static int ResumedConditionClass(MeaningOp operation, MeaningOp invocation, int condition)
    {
        return Length(operation) + ResultCost(invocation) + (2 * condition);
    }

    /// <summary>Returns where a record keeps one destination of the invocation before it.</summary>
    public static int ResumedDestination(MeaningOp operation, MeaningOp invocation, int successor)
    {
        return Length(operation) + ResultCost(invocation) + (2 * Conditions(invocation)) + successor;
    }

    /// <summary>
    /// Returns the number of values one operation's record has before any it has for the invocation before it.
    /// </summary>
    public static int Length(MeaningOp operation)
    {
        return Next(operation) + 1 + operation.Control.Successors.Count;
    }

    /// <summary>Returns the number of values one operation's destinations are taken under.</summary>
    public static int Conditions(MeaningOp operation)
    {
        return operation.Control.Successors.Count(successor => successor.Condition is not null);
    }

    /// <summary>
    /// Returns where a record keeps the class of a value. Values are the operands followed by the result and the
    /// conditions.
    /// </summary>
    public static int ClassOf(int value)
    {
        return 1 + (2 * value);
    }

    /// <summary>Returns where a record keeps the value that finds one of its values.</summary>
    public static int WordOf(int value)
    {
        return 2 + (2 * value);
    }

    /// <summary>Returns which value of a record one operation's result is.</summary>
    public static int ResultValue(MeaningOp operation)
    {
        return operation.Operands.Count;
    }

    /// <summary>Returns which value of a record the condition of one conditional destination is.</summary>
    public static int ConditionValue(MeaningOp operation, int condition)
    {
        return operation.Operands.Count + (operation.Result is null ? 0 : 1) + condition;
    }

    /// <summary>Returns where a record keeps the position control goes to next.</summary>
    public static int Next(MeaningOp operation)
    {
        return 1 + (2 * (operation.Operands.Count + (operation.Result is null ? 0 : 1) + Conditions(operation)));
    }

    /// <summary>Returns where a record keeps a destination. They follow the declared order.</summary>
    public static int Destination(MeaningOp operation, int successor)
    {
        return Next(operation) + 1 + successor;
    }

    private static int ResultCost(MeaningOp invocation)
    {
        return invocation.Result is null ? 0 : 2;
    }

    private static bool Executes(MeaningProgram program, MeaningOp operation)
    {
        if (!ResultEffects.Contains(operation.Effect)) return false;

        var successors = operation.Control.Successors;
        for (var at = 0; at + 1 < successors.Count; at++)
            if (successors[at].Condition is null)
                return false;

        return operation.Effect switch
        {
            MeaningEffect.Read => operation.Operands.Count == 1 && !program.Reaches.Contains(operation.Operands[0]),
            MeaningEffect.Write => operation.Result is null
                ? operation.Operands.Count == 2
                : operation.Operands.Count == 1 && !program.Reaches.Contains(operation.Result),
            MeaningEffect.Convert => operation.Result is not null,
            MeaningEffect.Compare => operation.Operands.Count == 2 && operation.Relation is not null,
            MeaningEffect.Return => operation.Operands.Count <= 1 && successors.Count == 0,
            MeaningEffect.Invoke => operation.Callee is not null || operation.EnteredBy is not null,
            MeaningEffect.Suspend => operation.Resumption == program.Id,
            MeaningEffect.Allocate or MeaningEffect.Release or MeaningEffect.Resume => operation.Operands.Count == 1,
            MeaningEffect.Distinguish or MeaningEffect.Ready => operation.Operands.Count is 1 or 2,
            MeaningEffect.Raise => operation.Operands.Count is 1 or 2,
            _ => true
        };
    }
}
