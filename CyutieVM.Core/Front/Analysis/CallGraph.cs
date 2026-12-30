using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Metadata;

namespace CyutieVM.Core.Front.Analysis;

/// <summary>The calls between the methods of one module.</summary>
internal sealed class CallGraph
{
    private CallGraph(IReadOnlyDictionary<MethodDefinition, IReadOnlyList<MethodDefinition>> callees)
    {
        Edges = callees;
    }

    public IReadOnlyDictionary<MethodDefinition, IReadOnlyList<MethodDefinition>> Edges { get; }

    public static CallGraph Build(IReadOnlyList<MethodDefinition> methods)
    {
        return new CallGraph(BuildEdges(methods));
    }

    public IReadOnlyList<MethodDefinition> Callees(MethodDefinition method)
    {
        return Edges.TryGetValue(method, out var callees) ? callees : [];
    }

    private static IReadOnlyDictionary<MethodDefinition, IReadOnlyList<MethodDefinition>> BuildEdges(
        IReadOnlyList<MethodDefinition> methods)
    {
        var known = new HashSet<MethodDefinition>(methods, ReferenceEqualityComparer.Instance);
        var graph =
            new Dictionary<MethodDefinition, IReadOnlyList<MethodDefinition>>(ReferenceEqualityComparer.Instance);
        foreach (var method in methods)
        {
            var callees = new List<MethodDefinition>();
            var seen = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
            if (method.CilMethodBody is { } body)
                foreach (var ins in body.Instructions)
                {
                    if (OwnDefinitions.FindMethod(ins.Operand) is not { } target)
                        continue;
                    if (ins.OpCode.Code == CilCode.Newobj && target.IsConstructor && !target.IsStatic)
                        continue;
                    if (target.GenericParameters.Count != 0)
                        continue;

                    if (known.Contains(target) && seen.Add(target))
                        callees.Add(target);

                    if (!target.IsVirtual) continue;

                    foreach (var candidate in Overrides(target, methods))
                        if (known.Contains(candidate) && seen.Add(candidate))
                            callees.Add(candidate);
                }

            graph[method] = callees;
        }

        return graph;
    }

    private static IEnumerable<MethodDefinition> Overrides(
        MethodDefinition slot, IReadOnlyList<MethodDefinition> methods)
    {
        if (slot.DeclaringType is not { } declaring || slot.Signature is not { } wanted)
            yield break;

        var comparer = new SignatureComparer();
        foreach (var candidate in methods)
        {
            if (ReferenceEquals(candidate, slot)) continue;
            if (!candidate.IsVirtual || candidate.Name != slot.Name) continue;
            if (candidate.Signature is not { } own || !comparer.Equals(own, wanted)) continue;
            if (candidate.DeclaringType is not { } owner) continue;
            if (!TypeHierarchy.Inherits(owner, declaring)) continue;

            yield return candidate;
        }
    }
}
