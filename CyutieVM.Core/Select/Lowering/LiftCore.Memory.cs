using CyutieVM.Core.EGraph;

namespace CyutieVM.Core.Select.Lowering;

internal sealed partial class LiftCore
{
    internal EClassId EmitPeek(EClassId address)
    {
        var load = Graph.Add(new ENode(ENodeOp.Load, [address, Effect], aux: 0));
        Effect = load;

        return load;
    }

    internal EClassId EmitPoke(EClassId address, EClassId value)
    {
        var store = Graph.Add(new ENode(ENodeOp.Store, [address, value, Effect], aux: 0));
        Effect = store;

        return store;
    }
}
