using AsmResolver.DotNet;
using CyutieVM.Core.Front.Cil;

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
        foreach (var called in LoopCalls(method))
            if (known.Contains(called) && !once.Contains(called) && hot.Add(called))
                pending.Enqueue(called);

        while (pending.Count > 0)
            foreach (var called in Calls(pending.Dequeue()))
                if (known.Contains(called) && !once.Contains(called) && hot.Add(called))
                    pending.Enqueue(called);

        return hot;
    }

    private static IEnumerable<MethodDefinition> LoopCalls(MethodDefinition method)
    {
        return method.CilMethodBody is { } body
            ? CilLoops.Find(body).Select(instruction => instruction.Operand).OfType<MethodDefinition>()
            : [];
    }

    private static IEnumerable<MethodDefinition> Calls(MethodDefinition method)
    {
        if (method.CilMethodBody is not { } body) yield break;

        foreach (var instruction in body.Instructions)
            if (instruction.Operand is MethodDefinition called)
                yield return called;
    }
}
