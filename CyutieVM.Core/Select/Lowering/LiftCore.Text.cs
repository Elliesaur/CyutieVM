using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select.Lowering;

// Text questions that this compile can decide become arithmetic or loads and the others become host calls. A choice of
// literals has no address but has a length if both arms do.
internal sealed partial class LiftCore
{
    private readonly Dictionary<EClassId, (EClassId Value, bool Wide)> _decimalOf = [];

    private readonly Dictionary<EClassId, string> _scalarReceivers = [];

    private readonly Dictionary<EClassId, (EClassId Sign, EClassId WhenTrue, EClassId WhenFalse)>
        _selections = [];

    private readonly Dictionary<EClassId, int> _settledLengths = [];

    private readonly Dictionary<EClassId, EClassId> _textLengths = [];

    private readonly Dictionary<EClassId, EClassId> _truthOf = [];

    internal void NoteTextLength(EClassId text, int length)
    {
        _settledLengths[text] = length;
    }

    internal void NoteTextLength(EClassId text, EClassId length)
    {
        _textLengths[text] = length;
    }

    internal void NoteScalarReceiver(EClassId value, string? declaring)
    {
        if (declaring is not null) _scalarReceivers[value] = declaring;
    }

    internal bool IsScalarReceiver(EClassId value, string declaring)
    {
        return _scalarReceivers.TryGetValue(value, out var held) && held == declaring;
    }

    internal void NoteTruthText(EClassId text, EClassId value)
    {
        _truthOf[text] = value;
    }

    internal void NoteDecimalText(EClassId text, EClassId value, bool wide)
    {
        _decimalOf[text] = (value, wide);
    }

    internal bool TryTextLength(EClassId text, out EClassId length)
    {
        if (_textLengths.TryGetValue(text, out length)) return true;

        if (_settledLengths.TryGetValue(text, out var settled)) length = EmitConst(Value.I64(settled));
        else if (LiteralRuns.TryGetValue(text, out var run))
            length = EmitLdLen(EmitConst(Value.I64(run)));
        else if (_truthOf.TryGetValue(text, out var truth))
            // The framework writes False and True whatever the culture.
            length = Graph.Add(new ENode(ENodeOp.Sub, [EmitConst(Value.I64(5)), truth]));
        else if (_decimalOf.TryGetValue(text, out var number))
            length = EmitDecimalLength(number.Value, number.Wide);
        else if (_selections.TryGetValue(text, out var chosen)) length = EmitChosenLength(chosen);
        else return false;

        _textLengths[text] = length;

        return true;
    }

    private EClassId EmitChosenLength(
        (EClassId Sign, EClassId WhenTrue, EClassId WhenFalse) chosen)
    {
        TryTextLength(chosen.WhenTrue, out var whenTrue);
        TryTextLength(chosen.WhenFalse, out var whenFalse);

        var mask = Graph.Add(new ENode(ENodeOp.Sub, [EmitConst(Value.I64(0)), chosen.Sign]));
        var differing = Graph.Add(new ENode(ENodeOp.Xor, [whenFalse, whenTrue]));

        return Graph.Add(new ENode(ENodeOp.Xor,
            [whenFalse, Graph.Add(new ENode(ENodeOp.And, [differing, mask]))]));
    }

    private bool KnowsTextLength(EClassId text)
    {
        return _textLengths.ContainsKey(text) || _settledLengths.ContainsKey(text)
                                              || LiteralRuns.ContainsKey(text)
                                              || _decimalOf.ContainsKey(text) || _truthOf.ContainsKey(text)
                                              || _selections.ContainsKey(text);
    }

    private void PropagateTextLength(EClassId merged, EClassId cond, EClassId whenTrue, EClassId whenFalse)
    {
        if (KnowsTextLength(merged)) return;
        if (!KnowsTextLength(whenTrue) || !KnowsTextLength(whenFalse)) return;

        _selections[merged] = (Decode(cond), whenTrue, whenFalse);
    }

    private EClassId EmitDecimalLength(EClassId value, bool wide)
    {
        var zero = EmitConst(Value.I64(0));
        var one = EmitConst(Value.I64(1));

        var sign = Decode(EmitCompare(CmpKind.Less, false, value, zero));
        var mask = Graph.Add(new ENode(ENodeOp.Sub, [zero, sign]));
        var magnitude = Graph.Add(new ENode(ENodeOp.Sub,
            [Graph.Add(new ENode(ENodeOp.Xor, [value, mask])), mask]));

        var highest = wide ? 1000000000000000000L : 1000000000L;
        var count = one;

        for (var power = 10L; power <= highest; power *= 10)
        {
            // The magnitude of the most negative value is one past the largest positive one. The walk is the same when
            // it is read as unsigned.
            var below = EmitCompare(CmpKind.Less, wide, magnitude, EmitConst(Value.I64(power)));
            count = EmitSelect(below, count, Graph.Add(new ENode(ENodeOp.Add, [count, one])));
        }

        // The host determines the sign length and records it where it writes the literals.
        var signLength = EmitLoadInd(
            EmitConst(Value.I64(TextLayout.SignLengthAddress(Geometry.ConstantClassOrigin))),
            0);

        return Graph.Add(new ENode(ENodeOp.Add,
            [count, Graph.Add(new ENode(ENodeOp.And, [signLength, mask]))]));
    }
}
