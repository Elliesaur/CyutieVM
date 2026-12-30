using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using Echo.DataFlow;
using Echo.Platforms.AsmResolver;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Finds the instructions of a body whose value decides how much memory the body allocates.</summary>
internal sealed class AllocationSizes
{
    private readonly HashSet<CilInstruction> _sizing = new(ReferenceEqualityComparer.Instance);
    private readonly CilMethodBody _body;
    private bool _all;
    private bool _isSettled;

    public AllocationSizes(CilMethodBody body)
    {
        _body = body;
    }

    /// <summary>Determines whether an instruction's value reaches the size of an allocation.</summary>
    public bool Sizes(CilInstruction instruction)
    {
        Resolve();

        return _all || _sizing.Contains(instruction);
    }

    // Built on the first query because it is the most expensive analysis. Declaring an unused local before that is
    // safe.
    private void Resolve()
    {
        if (_isSettled) return;

        _isSettled = true;
        if (!FindComputed()) return;

        DataFlowGraph<CilInstruction> graph;
        try
        {
            _body.Instructions.CalculateOffsets();
            _body.ConstructSymbolicFlowGraph(out graph);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _all = true;

            return;
        }

        HashSet<DataFlowNode<CilInstruction>> seen = [];
        Stack<DataFlowNode<CilInstruction>> pending = [];
        foreach (var node in graph.Nodes)
            if (!node.IsExternal && node.Instruction is { } instruction && Allocates(instruction))
                Push(node, pending);

        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (node.IsExternal || node.Instruction is not { } instruction || !seen.Add(node)) continue;

            _sizing.Add(instruction);
            Push(node, pending);
        }
    }

    // A size stated right before its allocation is that one instruction and needs no graph. Returns whether an
    // allocation is left whose size is computed.
    private bool FindComputed()
    {
        var code = _body.Instructions;
        HashSet<CilInstruction>? entered = null;
        var isComputed = false;
        for (var at = 0; at < code.Count; at++)
        {
            if (!Allocates(code[at])) continue;

            entered ??= [.. code.SelectMany(Targets)];
            if (at > 0 && code[at - 1].IsLdcI4() && !entered.Contains(code[at])) _sizing.Add(code[at - 1]);
            else isComputed = true;
        }

        return isComputed;
    }

    private static IEnumerable<CilInstruction> Targets(CilInstruction instruction)
    {
        var labels = instruction.Operand switch
        {
            ICilLabel label => [label],
            IEnumerable<ICilLabel> several => several,
            _ => []
        };

        return labels.OfType<CilInstructionLabel>().Select(label => label.Instruction).OfType<CilInstruction>();
    }

    private static bool Allocates(CilInstruction instruction)
    {
        return instruction.OpCode.Code is CilCode.Newarr or CilCode.Localloc;
    }

    private static void Push(DataFlowNode<CilInstruction> node, Stack<DataFlowNode<CilInstruction>> pending)
    {
        foreach (var dependency in node.StackDependencies)
        foreach (var source in dependency)
            pending.Push(source.Node);

        foreach (var dependency in node.VariableDependencies)
        foreach (var source in dependency)
            pending.Push(source.Node);
    }
}
