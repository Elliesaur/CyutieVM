using CyutieVM.Core.Values;

namespace CyutieVM.Core.EGraph.Rules;

internal abstract class AlgebraicRule : IRewriteRule
{
    protected const string Result = "result";

    public abstract string Name { get; }

    public abstract IEnumerable<RuleMatch> Search(EGraph graph);

    public void Apply(EGraph graph, RuleMatch match)
    {
        graph.Union(match.Root, match.Bindings[Result]);
    }

    protected static Dictionary<EClassId, Value> ConstantClasses(EGraph graph)
    {
        var result = new Dictionary<EClassId, Value>();
        foreach (var (cid, nodes) in graph.Classes())
        foreach (var node in nodes)
            if (node.Op == ENodeOp.Const)
            {
                result[cid] = node.Constant;
                break;
            }

        return result;
    }

    protected static bool IsConst(IReadOnlyDictionary<EClassId, Value> consts, EGraph graph, EClassId id, long value)
    {
        return consts.TryGetValue(graph.Find(id), out var v) && v.Tag == ValueTag.I64 && v.AsI64() == value;
    }

    protected static RuleMatch Rewrite(EClassId root, EClassId result)
    {
        return new RuleMatch(root, new Dictionary<string, EClassId> { [Result] = result });
    }
}
