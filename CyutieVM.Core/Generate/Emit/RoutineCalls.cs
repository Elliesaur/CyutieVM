namespace CyutieVM.Core.Generate.Emit;

/// <summary>Records which routine of an emission calls which.</summary>
internal sealed class RoutineCalls
{
    private readonly Dictionary<ApiMethod, HashSet<ApiMethod>> _calls = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<ApiMethod> _rooted = new(ReferenceEqualityComparer.Instance);

    /// <summary>Records a call. With no body open the callee becomes a root.</summary>
    public void Record(ApiMethod? caller, ApiMethod called)
    {
        if (caller is null)
        {
            _rooted.Add(called);

            return;
        }

        if (!_calls.TryGetValue(caller, out var callees))
        {
            callees = new HashSet<ApiMethod>(ReferenceEqualityComparer.Instance);
            _calls[caller] = callees;
        }

        callees.Add(called);
    }

    /// <summary>Records a routine that is called from outside the emission.</summary>
    public void Root(ApiMethod routine)
    {
        _rooted.Add(routine);
    }

    public IReadOnlySet<ApiMethod> Unreached(
        IReadOnlyCollection<ApiMethod> declared, IReadOnlyCollection<ApiMethod> entered)
    {
        var reached = new HashSet<ApiMethod>(ReferenceEqualityComparer.Instance);
        var work = new Queue<ApiMethod>();
        foreach (var root in _rooted.Concat(entered))
            if (reached.Add(root))
                work.Enqueue(root);

        while (work.Count > 0)
        {
            if (!_calls.TryGetValue(work.Dequeue(), out var callees)) continue;

            foreach (var called in callees)
                if (reached.Add(called))
                    work.Enqueue(called);
        }

        return new HashSet<ApiMethod>(
            declared.Where(routine => !routine.CallsHost && !reached.Contains(routine)),
            ReferenceEqualityComparer.Instance);
    }
}
