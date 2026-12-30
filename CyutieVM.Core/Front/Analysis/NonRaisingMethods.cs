using AsmResolver.DotNet;

namespace CyutieVM.Core.Front.Analysis;

internal sealed class NonRaisingMethods
{
    private readonly HashSet<MethodDefinition> _quiet;

    private NonRaisingMethods(HashSet<MethodDefinition> quiet)
    {
        _quiet = quiet;
    }

    public static NonRaisingMethods None { get; } = new(new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance));

    public static NonRaisingMethods Build(IEnumerable<MethodDefinition> roots, Func<MethodDefinition, bool> isLoud, NonRaisingJudge judge)
    {
        var found = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
        var loud = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
        var callers = new Dictionary<MethodDefinition, List<MethodDefinition>>(ReferenceEqualityComparer.Instance);
        var pending = new Queue<MethodDefinition>();
        foreach (var root in roots)
            if (found.Add(root))
                pending.Enqueue(root);

        while (pending.Count > 0)
        {
            var method = pending.Dequeue();
            var callees = new List<MethodDefinition>();
            if (CanRaiseAlone(method, isLoud, judge, callees))
            {
                loud.Add(method);

                continue;
            }

            foreach (var callee in callees)
            {
                if (!callers.TryGetValue(callee, out var list)) callers[callee] = list = [];
                list.Add(method);
                if (found.Add(callee)) pending.Enqueue(callee);
            }
        }

        var spread = new Queue<MethodDefinition>(loud);
        while (spread.Count > 0)
        {
            if (!callers.TryGetValue(spread.Dequeue(), out var list)) continue;

            foreach (var caller in list)
                if (loud.Add(caller))
                    spread.Enqueue(caller);
        }

        found.ExceptWith(loud);

        return new NonRaisingMethods(found);
    }

    public bool Contains(MethodDefinition? method)
    {
        return method is not null && _quiet.Contains(method);
    }

    private static bool CanRaiseAlone(
        MethodDefinition method, Func<MethodDefinition, bool> isLoud, NonRaisingJudge judge, List<MethodDefinition> callees)
    {
        if (method.CilMethodBody is not { } body || isLoud(method)) return true;

        for (var at = 0; at < body.Instructions.Count; at++)
        {
            var step = judge(method, at, out var callee);
            if (step == NonRaisingStep.Loud) return true;
            if (step == NonRaisingStep.Call) callees.Add(callee!);
        }

        return false;
    }
}
