using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Protection.Mba;

/// <summary>A function that combines a chosen word with a value.</summary>
internal sealed class MaskFunction
{
    public enum Form
    {
        ExclusiveOr,

        Sum,

        Difference
    }

    private readonly ulong _word;

    private MaskFunction(Form applied, ulong word)
    {
        UsedForm = applied;
        _word = word;
    }

    public Form UsedForm { get; }

    public static MaskFunction Draw(ulong word, byte spelling)
    {
        return new MaskFunction((Form)(spelling % 3), word);
    }

    public ulong Apply(ulong value)
    {
        return UsedForm switch
        {
            Form.ExclusiveOr => value ^ _word,
            Form.Sum => unchecked(value + _word),
            _ => unchecked(value - _word)
        };
    }

    public EClassId Build(EGraph.EGraph graph, EClassId value)
    {
        var word = graph.AddConst(Value.I64(unchecked((long)_word)));
        var operation = UsedForm switch
        {
            Form.ExclusiveOr => ENodeOp.Xor,
            Form.Sum => ENodeOp.Add,
            _ => ENodeOp.Sub
        };

        return graph.Add(new ENode(operation, [value, word]));
    }
}
