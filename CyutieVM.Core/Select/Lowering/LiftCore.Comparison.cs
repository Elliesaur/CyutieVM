using CyutieVM.Core.Protection.Diffusion;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering;

// A compare leaves flags and not a value. A flags-only compare kept across another compare would read the wrong one.
internal sealed partial class LiftCore
{
    internal EClassId EmitCompare(int cmpSelector, bool unsigned, EClassId a, EClassId b)
    {
        if (unsigned)
            return EmitUnsignedCompare(cmpSelector, a, b);

        // An equality that depends on only one input would reveal it. Folding an unread argument into both operands
        // leaves the result unchanged and hides the input better.
        if (WidensResidue && cmpSelector == CmpKind.Equal && Unread(a, b) is { } argument)
        {
            var fold = DiffusionMixer.Fold();
            var state = EmitParam(argument);
            a = fold.Build(Graph, state, a);
            b = fold.Build(Graph, state, b);
        }

        var cmp = Graph.Add(new ENode(ENodeOp.Cmp, [a, b, Effect], aux: cmpSelector));
        _pendingCompares.Add(cmp);
        return cmp;
    }

    private EClassId EmitUnsignedCompare(int cmpSelector, EClassId a, EClassId b)
    {
        var (lo, hi) = cmpSelector switch
        {
            CmpKind.Less => (a, b),
            CmpKind.Greater => (b, a),
            _ => throw new NotSupportedException(
                $"Unsigned compare selector {cmpSelector} is not an ordered comparison.")
        };

        var cmp = Graph.Add(new ENode(ENodeOp.Cmp,
            [UnsignedBorrow(lo, hi), EmitConst(Value.I64(0)), Effect], aux: CmpKind.Less));
        _pendingCompares.Add(cmp);
        return cmp;
    }

    private EClassId UnsignedBorrow(EClassId a, EClassId b)
    {
        var notA = EmitUnary(ENodeOp.Not, a);
        return EmitBinary(ENodeOp.Or,
            EmitBinary(ENodeOp.And, notA, b),
            EmitBinary(ENodeOp.And, EmitBinary(ENodeOp.Or, notA, b), EmitBinary(ENodeOp.Sub, a, b)));
    }

    internal EClassId EmitUnsignedLessValue(EClassId a, EClassId b)
    {
        return EmitShiftRightUnsigned(UnsignedBorrow(a, b), Width.Int64, EmitConst(Value.I64(63)));
    }

    internal bool IsPendingCompare(EClassId id)
    {
        return _pendingCompares.Contains(id);
    }

    internal EClassId EmitZeroCompare(EClassId value)
    {
        return EmitCompare(CmpKind.Equal, false, Decode(value), EmitConst(Value.I64(0)));
    }

    internal EClassId EmitSelect(EClassId cond, EClassId whenTrue, EClassId whenFalse)
    {
        if (whenTrue == whenFalse) return whenTrue;
        var region = Graph.Add(new ENode(ENodeOp.Region, [Effect]));
        var merged = Graph.Add(new ENode(ENodeOp.SelectOnCompare, [cond, whenTrue, whenFalse, region]));
        ReferenceKinds.Merge(merged, whenTrue, whenFalse);
        PropagateTextLength(merged, cond, whenTrue, whenFalse);
        return merged;
    }

    internal EClassId Decode(EClassId value)
    {
        if (!_pendingCompares.Contains(value))
            return value;

        return EmitSelect(value, EmitConst(Value.I64(1)), EmitConst(Value.I64(0)));
    }

    internal EClassId EmitIsNonZero(EClassId value)
    {
        var negated = Graph.Add(new ENode(ENodeOp.Sub, [EmitConst(Value.I64(0)), value]));
        var either = Graph.Add(new ENode(ENodeOp.Or, [value, negated]));
        return Graph.Add(new ENode(ENodeOp.Shr, [either, EmitConst(Value.I64(63))]));
    }

    private int? Unread(EClassId a, EClassId b)
    {
        if (ArgumentCount <= 1) return null;

        HashSet<int> read = [];
        Arguments(a, read, []);
        Arguments(b, read, []);

        for (var argument = 0; argument < ArgumentCount; argument++)
            if (!read.Contains(argument))
                return argument;

        return null;
    }

    private void Arguments(EClassId cid, HashSet<int> found, HashSet<EClassId> seen)
    {
        var at = Graph.Find(cid);
        if (!seen.Add(at)) return;
        if (!Graph.Classes().TryGetValue(at, out var nodes)) return;

        foreach (var node in nodes)
        {
            if (node.Op == ENodeOp.Param) found.Add(node.Aux);

            foreach (var child in node.Children) Arguments(child, found, seen);
        }
    }
}
