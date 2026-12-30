using CyutieVM.Core.EGraph;

namespace CyutieVM.Core.Select.Sets;

/// <summary>Describes how each operation of this representation is written in one set.</summary>
internal sealed class SetLowering
{
    private static readonly IReadOnlyDictionary<ENodeOp, int> Tables = new Dictionary<ENodeOp, int>
    {
        [ENodeOp.And] = 0b1000,
        [ENodeOp.Or] = 0b1110,
        [ENodeOp.Xor] = 0b0110,
        [ENodeOp.Not] = 0b0011
    };

    private static readonly ENodeOp[] Required =
    [
        ENodeOp.And, ENodeOp.Or, ENodeOp.Xor, ENodeOp.Not,
        ENodeOp.Add, ENodeOp.Sub, ENodeOp.Shl, ENodeOp.Shr
    ];

    private readonly IReadOnlyDictionary<BranchSense, BranchPlan> _branches;
    private readonly IReadOnlyDictionary<ENodeOp, SetTerm> _spelled;

    private SetLowering(
        SetDefinition set,
        IReadOnlyDictionary<ENodeOp, SetTerm> spelled,
        IReadOnlyDictionary<BranchSense, BranchPlan> branches)
    {
        Set = set;
        _spelled = spelled;
        _branches = branches;
    }

    public SetDefinition Set { get; }

    public IEnumerable<ENodeOp> Lowered => _spelled.Keys;

    public static SetLowering? For(SetDefinition set)
    {
        var reached = BitwiseSupport.Of(set);
        Dictionary<ENodeOp, SetTerm> spelled = [];

        foreach (var (op, table) in Tables)
            if (reached.TryGetValue(table, out var term))
                spelled[op] = term;

        foreach (var op in (ENodeOp[])
                 [
                     ENodeOp.Add, ENodeOp.Sub, ENodeOp.Mul, ENodeOp.Shl, ENodeOp.Shr,
                     ENodeOp.DivUn, ENodeOp.RemUn, ENodeOp.Div, ENodeOp.Rem
                 ])
            if (Derived(set, op, spelled) is { } derived)
                spelled[op] = derived;

        var branches = BranchSupport.Of(set);
        if (Required.Any(op => !spelled.ContainsKey(op))) return null;
        if (BranchSenses.All.Any(sense => !branches.ContainsKey(sense))) return null;

        return new SetLowering(set, spelled, branches);
    }

    public SetTerm Of(ENodeOp op)
    {
        return _spelled.TryGetValue(op, out var term)
            ? term
            : throw new NotSupportedException(
                $"This set encodes {string.Join(", ", _spelled.Keys)} and was given {op}. A set "
                + "that cannot encode an operation refuses a program that uses it.");
    }

    public BranchPlan Branch(BranchSense sense)
    {
        return _branches.TryGetValue(sense, out var plan)
            ? plan
            : throw new NotSupportedException(
                $"This set's jumps do not decide a branch taken on {BranchSenses.NameOf(sense)}. A viable set does and "
                + "this lowering was built from one that is not.");
    }

    /// <summary>Returns the size of one operation in this set's operations and reads.</summary>
    public int Cost(ENodeOp op)
    {
        return Of(op).Size;
    }

    public EClassId Build(ENodeOp op, EGraph.EGraph graph, EClassId x, EClassId y)
    {
        return Of(op).Build(graph, x, y);
    }

    private static SetTerm? Derived(
        SetDefinition set, ENodeOp op, IReadOnlyDictionary<ENodeOp, SetTerm> spelled)
    {
        var x = SetTerm.Reads(true);
        var y = SetTerm.Reads(false);
        var zero = SetTerm.Literal(0);
        var one = SetTerm.Literal(1);

        return op switch
        {
            ENodeOp.Add => FindOperation(set, "add") is { } add ? SetTerm.Of(add, x, y)
                : FindOperation(set, "subtract") is { } sub
                    ? FindOperation(set, "negate") is { } neg
                        ? SetTerm.Of(sub, x, SetTerm.Of(neg, y, y))
                        : SetTerm.Of(sub, x, SetTerm.Of(sub, zero, y))
                : FindOperation(set, "reverse subtract") is { } rsub
                    ? SetTerm.Of(rsub, SetTerm.Of(rsub, x, zero), y)
                    : null,

            ENodeOp.Sub => FindOperation(set, "subtract") is { } sub ? SetTerm.Of(sub, x, y)
                : FindOperation(set, "reverse subtract") is { } rsub ? SetTerm.Of(rsub, y, x)
                : FindOperation(set, "add") is { } add
                    ? FindOperation(set, "negate") is { } neg
                        ? SetTerm.Of(add, x, SetTerm.Of(neg, y, y))
                        : spelled.TryGetValue(ENodeOp.Not, out var not)
                            ? SetTerm.Of(add, x, SetTerm.Of(add, not.WithWordsSwapped(), one))
                            : null
                    : null,

            ENodeOp.Mul => FindOperation(set, "multiply") is { } mul ? SetTerm.Of(mul, x, y) : null,

            // None of these four can be derived. A set provides one or the backend writes the routine.
            ENodeOp.DivUn => FindOperation(set, "divide") is { } divide ? SetTerm.Of(divide, x, y) : null,
            ENodeOp.RemUn => FindOperation(set, "remainder") is { } rem ? SetTerm.Of(rem, x, y) : null,
            ENodeOp.Div => FindOperation(set, "divide signed") is { } signed ? SetTerm.Of(signed, x, y) : null,
            ENodeOp.Rem => FindOperation(set, "remainder signed") is { } signedRem
                ? SetTerm.Of(signedRem, x, y)
                : null,

            // A rotation cannot build a shift by a variable amount because the mask would itself need a shift.
            ENodeOp.Shl => FindOperation(set, "shift left") is { } shl ? SetTerm.Of(shl, x, y) : null,
            ENodeOp.Shr => FindOperation(set, "shift right") is { } shr ? SetTerm.Of(shr, x, y) : null,
            _ => null
        };
    }

    private static OperationDefinition? FindOperation(SetDefinition set, string name)
    {
        return set.Operations.FirstOrDefault(
            operation => string.Equals(operation.Name, name, StringComparison.Ordinal));
    }
}
