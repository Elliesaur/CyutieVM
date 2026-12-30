using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Sets;

internal static class MachineInstructionSet
{
    public static SetDefinition Definition { get; } = new("the machine's own eleven",
    [
        // Add is also the move into a cleared destination and the only operation that sets the flags for the jumps.
        new OperationDefinition("add", OperationGroup.Arithmetic,
            OperationRole.Move | OperationRole.FlagSetter,
            (graph, a, b) => Binary(graph, ENodeOp.Add, a, b), (a, b) => unchecked(a + b))
            { Flags = FlagRule.Additive, Term = Term.Of(ENodeOp.Add, X, Y) },

        // BranchSupport shows that these two jumps decide all six senses.
        new OperationDefinition("jump if less", OperationGroup.Conditional, OperationRole.None,
            NoExpression, NoValue) { TransfersOn = BranchSense.Less },
        new OperationDefinition("jump if less or equal", OperationGroup.Conditional, OperationRole.None,
            NoExpression, NoValue) { TransfersOn = BranchSense.LessOrEqual },

        // Masking with the zero register also clears a destination. Every store begins that way.
        new OperationDefinition("and", OperationGroup.Bitwise, OperationRole.Clear,
            (graph, a, b) => Binary(graph, ENodeOp.And, a, b), (a, b) => a & b)
            { Term = Term.Of(ENodeOp.And, X, Y) },

        new OperationDefinition("not", OperationGroup.Bitwise, OperationRole.None,
            (graph, a, _) => graph.Add(new ENode(ENodeOp.Not, [a])), (a, _) => ~a)
            { Term = Term.Of(ENodeOp.Not, X) },

        // Shifts use the low six bits of the amount.
        new OperationDefinition("shift left", OperationGroup.BitMovement, OperationRole.None,
            (graph, a, b) => Binary(graph, ENodeOp.Shl, a, b), (a, b) => a << (int)(b & 63))
            { Term = Term.Of(ENodeOp.Shl, X, Y) },

        new OperationDefinition("shift right", OperationGroup.BitMovement, OperationRole.None,
            (graph, a, b) => Binary(graph, ENodeOp.Shr, a, b), (a, b) => a >> (int)(b & 63))
            { Term = Term.Of(ENodeOp.Shr, X, Y) },

        new OperationDefinition("syscall", OperationGroup.External, OperationRole.None,
            NoExpression, NoValue),

        // This must stay last because its index is the position its opcode is numbered at.
        new OperationDefinition("move", OperationGroup.BitMovement, OperationRole.Move,
            (_, _, b) => b, (_, b) => b)
            { Term = Y },

        new OperationDefinition("complement", OperationGroup.Bitwise, OperationRole.None,
            (graph, _, b) => graph.Add(new ENode(ENodeOp.Not, [b])), (_, b) => ~b)
            { Term = Term.Of(ENodeOp.Not, Y) },

        new OperationDefinition("negate", OperationGroup.Arithmetic, OperationRole.None,
            (graph, _, b) => Negated(graph, b), (_, b) => unchecked(0UL - b))
            { Term = Term.Of(ENodeOp.Add, Term.Of(ENodeOp.Not, Y), Term.Literal(1)) }
    ]);

    private static Term X => Term.Reads(true);

    private static Term Y => Term.Reads(false);

    private static EClassId Binary(EGraph.EGraph graph, ENodeOp op, EClassId a, EClassId b)
    {
        return graph.Add(new ENode(op, [a, b]));
    }

    private static EClassId Negated(EGraph.EGraph graph, EClassId word)
    {
        var complement = graph.Add(new ENode(ENodeOp.Not, [word]));

        return graph.Add(new ENode(ENodeOp.Add, [complement, graph.Add(new ENode(ENodeOp.Const, [], Value.I64(1)))]));
    }

    private static EClassId NoExpression(EGraph.EGraph graph, EClassId a, EClassId b)
    {
        throw new NotSupportedException(
            "This operation transfers control or leaves the program. It computes no word and has no expression. Read "
            + "its group.");
    }

    private static ulong NoValue(ulong a, ulong b)
    {
        throw new NotSupportedException(
            "This operation transfers control or leaves the program and computes no word. Read its group.");
    }
}
