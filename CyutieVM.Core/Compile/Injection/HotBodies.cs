using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using Echo.ControlFlow;
using Echo.Graphing.Analysis.Connectivity;
using Echo.Platforms.AsmResolver;

namespace CyutieVM.Core.Compile.Injection;

/// <summary>Finds the injected bodies that a loop reaches.</summary>
internal static class HotBodies
{
    public static IReadOnlySet<MethodDefinition> Find(IReadOnlyList<MethodDefinition> methods)
    {
        return Find(methods, new HashSet<MethodDefinition>());
    }

    /// <summary>
    ///     Finds the bodies a loop reaches without the ones that run once per host entry or what only those call.
    /// </summary>
    public static IReadOnlySet<MethodDefinition> Find(
        IReadOnlyList<MethodDefinition> methods, IReadOnlySet<MethodDefinition> once)
    {
        var known = new HashSet<MethodDefinition>(methods);
        var hot = new HashSet<MethodDefinition>();
        Queue<MethodDefinition> pending = [];

        foreach (var method in methods)
        foreach (var called in GetLoopCallees(method))
            if (known.Contains(called) && !once.Contains(called) && hot.Add(called))
                pending.Enqueue(called);

        while (pending.Count > 0)
            foreach (var called in Calls(pending.Dequeue()))
                if (known.Contains(called) && !once.Contains(called) && hot.Add(called))
                    pending.Enqueue(called);

        return hot;
    }

    private static IEnumerable<MethodDefinition> GetLoopCallees(MethodDefinition method)
    {
        if (method.CilMethodBody is not { } body || !JumpsBack(body)) return [];

        ControlFlowGraph<CilInstruction> graph;
        try
        {
            graph = body.ConstructStaticFlowGraph();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A body that Echo cannot read is treated as a loop. The only cost is less protection for what it calls.
            return Calls(method);
        }

        return graph.FindStronglyConnectedComponents()
            .Select(part => part.Cast<ControlFlowNode<CilInstruction>>().ToList())
            .Where(part => part.Count > 1 || part[0].HasSuccessor(part[0]))
            .SelectMany(part => part)
            .SelectMany(node => node.Contents.Instructions)
            .Select(instruction => instruction.Operand)
            .OfType<MethodDefinition>();
    }

    private static bool JumpsBack(CilMethodBody body)
    {
        var instructions = body.Instructions;
        instructions.CalculateOffsets();

        foreach (var instruction in instructions)
        {
            if (CilFlow.OnlyFallsThrough(instruction)) continue;

            foreach (var label in instruction.Labels())
                if (label.Offset <= instruction.Offset)
                    return true;
        }

        return false;
    }

    private static IEnumerable<MethodDefinition> Calls(MethodDefinition method)
    {
        if (method.CilMethodBody is not { } body) yield break;

        foreach (var instruction in body.Instructions)
            if (instruction.Operand is MethodDefinition called)
                yield return called;
    }
}
