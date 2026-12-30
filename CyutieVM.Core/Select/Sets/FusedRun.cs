using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select.Sets;

/// <summary>Represents one run of instructions that a set may provide as a single operation.</summary>
internal sealed record FusedRun
{
    /// <summary>Gets the runs a build may fuse in order of decreasing length.</summary>
    public static IReadOnlyList<FusedRun> Vocabulary { get; } =
    [
        // A chosen set already has a "negate" that works on the destination in place. Reusing that name would
        // miscompile.
        new FusedRun
        {
            Name = "negate second",
            Idiom = Opcode.Negate,
            Run = [Opcode.Move, Opcode.Not, Opcode.Add],
            Constrains = run => IsOne(run[2].Src),
            Term = Term.Of(ENodeOp.Add, Term.Of(ENodeOp.Not, Second), Term.Literal(1)),
            Build = (graph, _, b) => Increment(graph, Complement(graph, b)),
            Apply = (_, b) => unchecked(0UL - b),
            Group = OperationGroup.Arithmetic
        },
        new FusedRun
        {
            Name = Isa.Complementing,
            Idiom = Opcode.Complement,
            Run = [Opcode.Move, Opcode.Not],
            Term = Term.Of(ENodeOp.Not, Second),
            Build = (graph, _, b) => Complement(graph, b),
            Apply = (_, b) => ~b,
            Group = OperationGroup.Bitwise
        }
    ];

    public required string Name { get; init; }

    public required Opcode Idiom { get; init; }

    public required IReadOnlyList<Opcode> Run { get; init; }

    /// <summary>Gets what this operation computes. Its handler is generated from this.</summary>
    public required Term Term { get; init; }

    /// <summary>Gets the expression that a proof reads.</summary>
    public required Func<EGraph.EGraph, EClassId, EClassId, EClassId> Build { get; init; }

    public required Func<ulong, ulong, ulong> Apply { get; init; }

    public required OperationGroup Group { get; init; }

    /// <summary>Gets which instruction of the run contains the operand the fused one reads as its source.</summary>
    public int SourceAt { get; init; }

    /// <summary>Gets any further constraint on the run's operands beyond writing one destination.</summary>
    public Func<IReadOnlyList<Instruction>, bool>? Constrains { get; init; }

    public OperationDefinition Operation()
    {
        return new OperationDefinition(Name, Group, OperationRole.None, Build, Apply)
        {
            Term = Term,
            FusedRun = this
        };
    }

    public bool MatchesAt(IReadOnlyList<Instruction> code, int at)
    {
        if (at < 0 || at + Run.Count > code.Count) return false;

        if (code[at].Dst is not { Kind: OperandKind.Register, IsIndirect: false } destination) return false;

        for (var step = 0; step < Run.Count; step++)
        {
            var one = code[at + step];
            if (one.Op != Run[step]) return false;
            if (one.Dst.Kind != OperandKind.Register || one.Dst.IsIndirect) return false;
            if (one.Dst.Register != destination.Register) return false;
        }

        if (Constrains is null) return true;

        var matched = new Instruction[Run.Count];
        for (var step = 0; step < Run.Count; step++) matched[step] = code[at + step];

        return Constrains(matched);
    }

    private static Term Second => Term.Reads(false);

    private static bool IsOne(Operand operand)
    {
        return operand is { Kind: OperandKind.Immediate, IsIndirect: false } && operand.Immediate.RawBits() == 1;
    }

    private static EClassId Complement(EGraph.EGraph graph, EClassId word)
    {
        return graph.Add(new ENode(ENodeOp.Not, [word]));
    }

    private static EClassId Increment(EGraph.EGraph graph, EClassId word)
    {
        return graph.Add(new ENode(ENodeOp.Add, [word, graph.Add(new ENode(ENodeOp.Const, [], Value.I64(1)))]));
    }
}
