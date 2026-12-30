using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Inlining;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Select.Lowering;

// Splices a simple callee's body into the caller's block. Only a narrow shape is admitted because a wrong inline
// changes behavior.
internal sealed partial class BlockLowerer
{
    private EClassId? TryInlineLeaf(CilInstruction callInstruction, IMethodDescriptor calleeRef, EClassId[] args)
    {
        if (_inlinePolicy is null)
            return null;
        if (calleeRef is not MethodDefinition callee)
            return null;
        if (!_inlinePolicy.IsEligible(callee, CallSiteKind.ResolvedCall))
            return null;

        if (!callee.IsStatic)
        {
            // An instance leaf is inlined only at a plain call. A callvirt checks the receiver for null and the inlined
            // body would lose that. A newobj receiver cannot be null.
            if (callInstruction.OpCode.Code != CilCode.Call
                && !(callee.IsConstructor && callInstruction.OpCode.Code == CilCode.Newobj))
                return null;
            if (callee.DeclaringType is not { } declaringType || declaringType.IsValueType)
                return null;
        }

        var expectedArgs = callee.Parameters.Count + (callee.IsStatic ? 0 : 1);
        if (expectedArgs != args.Length)
            return null;
        if (!IsSimpleLeafShape(callee, out var calleeCfg))
            return null;

        var calleeInstructions = callee.CilMethodBody!.Instructions.Count;
        if (calleeInstructions > _inlineBudgetRemaining)
            return null;

        try
        {
            var spliced = SpliceLeafBody(callee, calleeCfg, args);
            // Charge the budget only after the splice has happened.
            _inlineBudgetRemaining -= calleeInstructions;
            // Dead method elimination reads these sites. Add one only after the splice has succeeded.
            _inlinedSites?.Add(callInstruction);
            return spliced;
        }
        catch (UnsupportedIlException)
        {
            return null;
        }
    }

    private static bool IsElidedBaseConstructorCall(MethodDefinition callee, CilInstruction ins)
    {
        if (!callee.IsConstructor) return false;
        if (ins.OpCode.Code != CilCode.Call) return false;
        if (ins.Operand is not IMethodDescriptor baseCtor) return false;
        if (baseCtor.Name != ".ctor") return false;
        if (baseCtor.DeclaringType is TypeDefinition) return false;

        return FrameworkBaseState.TryBaseConstructorCells(baseCtor, out _) || FrameworkBaseState.IsStateless(baseCtor);
    }

    internal static bool IsSimpleLeafShape(MethodDefinition callee, out EchoCfg cfg)
    {
        cfg = null!;
        if (callee.CilMethodBody is not { } body)
            return false;

        foreach (var ins in body.Instructions)
        {
            if (IsElidedBaseConstructorCall(callee, ins)) continue;

            switch (ins.OpCode.Code)
            {
                case CilCode.Call or CilCode.Callvirt or CilCode.Calli or CilCode.Newobj:
                    return false;
            }
        }

        try
        {
            cfg = EchoCfg.Build(callee);
        }
        catch
        {
            return false;
        }

        return cfg.ExceptionHandlers.Count == 0 && cfg.Blocks.Count == 1;
    }

    private EClassId SpliceLeafBody(MethodDefinition callee, EchoCfg calleeCfg, EClassId[] args)
    {
        var calleeSsa = SsaBuilder.Build(calleeCfg);
        var calleeBlock = calleeCfg.Blocks[0];

        // The callee is lowered with none of this method's own facts.
        var calleeContext = _compile.ForSplicedLeaf(callee, _core.Convention, _core.DisableChecks);

        var calleeCode = Lower(calleeBlock, calleeSsa, calleeContext);

        if (calleeCode.ReturnValue is not { } calleeReturn)
            throw Unsupported(null, "A leaf callee with no return value cannot be inlined.");

        // The callee graph is not saturated and each class has one node.
        var nodeOf = new Dictionary<EClassId, ENode>();
        foreach (var (id, nodes) in calleeCode.Graph.Classes())
            nodeOf[id] = nodes[0];

        var copied = new Dictionary<EClassId, EClassId>();

        // A Param aux is the physical argument index with an instance receiver as 0. It matches args because multi slot
        // parameters fail the arity check.

        EClassId Copy(EClassId calleeId)
        {
            calleeId = calleeCode.Graph.Find(calleeId);
            if (copied.TryGetValue(calleeId, out var already))
                return already;

            if (!nodeOf.TryGetValue(calleeId, out var node))
                throw Unsupported(null, "The inlined callee referenced a class with no backing node.");

            EClassId result;
            switch (node.Op)
            {
                case ENodeOp.Param:
                    var argPos = node.Aux;
                    if (argPos < 0 || argPos >= args.Length)
                        throw Unsupported(null,
                            $"The inlined callee read parameter {node.Aux} outside the {args.Length} bound "
                            + "argument(s).");
                    result = args[argPos];
                    break;

                case ENodeOp.Effect:
                    result = _core.Effect;
                    break;

                case ENodeOp.BlockInput:
                    // A single-block entry callee has no live-ins. A BlockInput would be an unbound value.
                    throw Unsupported(null,
                        "The inlined callee produced a block-input leaf that has no binding in the caller.");

                default:
                    var children = new EClassId[node.Children.Length];
                    for (var i = 0; i < children.Length; i++)
                        children[i] = Copy(node.Children[i]);
                    result = _core.Graph.Add(new ENode(node.Op, children, node.Constant, node.Aux));
                    break;
            }

            copied[calleeId] = result;
            return result;
        }

        var splicedReturn = Copy(calleeReturn);
        // Later memory operations of the caller must be ordered after the inlined body.
        _core.Effect = Copy(calleeCode.Effect);
        return splicedReturn;
    }
}
