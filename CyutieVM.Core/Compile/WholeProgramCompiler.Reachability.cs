using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Inlining;
using CyutieVM.Core.Front.Analysis;
using CyutieVM.Core.Front.Cil;
using MethodAttributes = AsmResolver.PE.DotNet.Metadata.Tables.MethodAttributes;

namespace CyutieVM.Core;

// A callee that every caller inlined is left out of the blob.
public sealed partial class WholeProgramCompiler
{
    internal static bool ReachableFromThisAssembly(MethodDefinition method)
    {
        return (method.Attributes & MethodAttributes.MemberAccessMask)
            is MethodAttributes.Assembly or MethodAttributes.FamilyOrAssembly or MethodAttributes.Public;
    }

    private static List<MethodDefinition> FindFullyInlinedCallees(
        ModuleLift lift,
        IReadOnlyList<MethodDefinition> attempt,
        MethodDefinition entryMethod,
        IReadOnlySet<MethodDefinition> gracefulSet,
        IReadOnlyCollection<CilInstruction> inlinedSites,
        IReadOnlyDictionary<MethodDefinition, IReadOnlyList<MethodDefinition>> callGraph)
    {
        var inlined = new HashSet<CilInstruction>(inlinedSites, ReferenceEqualityComparer.Instance);
        var policy = new InlinePolicy(callGraph);
        var eliminated = new List<MethodDefinition>();

        var everyReferenceInlined = new Dictionary<MethodDefinition, bool>(ReferenceEqualityComparer.Instance);
        foreach (var lifted in lift.Methods)
        {
            if (lifted.CilMethodBody is not { } body) continue;
            foreach (var ins in body.Instructions)
                if (MethodOf(ins.Operand) is { } named)
                    everyReferenceInlined[named] =
                        everyReferenceInlined.GetValueOrDefault(named, true) && inlined.Contains(ins);
        }

        foreach (var callee in attempt)
        {
            if (ReferenceEquals(callee, entryMethod)) continue;
            if (gracefulSet.Contains(callee)) continue;
            if (callee.IsVirtual) continue;
            if (policy.IsReflectionTarget(callee)) continue;

            if (everyReferenceInlined.TryGetValue(callee, out var allInlined) && allInlined)
                eliminated.Add(callee);
        }

        return eliminated;
    }

    private static MethodDefinition? MethodOf(object? operand)
    {
        return operand switch
        {
            MethodDefinition m => m,
            MethodSpecification ms => MethodOf(ms.Method),
            _ => null
        };
    }

    private static MethodDefinition? FirstUnvirtualizable(
        MethodDefinition root,
        IReadOnlyDictionary<MethodDefinition, IReadOnlyList<MethodDefinition>> callGraph,
        HashSet<MethodDefinition> virtualizable)
    {
        var seen = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance) { root };
        var pending = new Stack<MethodDefinition>([root]);
        while (pending.Count > 0)
        {
            var method = pending.Pop();
            if (!virtualizable.Contains(method))
                return method;
            foreach (var callee in callGraph.GetValueOrDefault(method) ?? [])
                if (seen.Add(callee))
                    pending.Push(callee);
        }

        return null;
    }

    private static IReadOnlyDictionary<MethodDefinition, IReadOnlyList<MethodDefinition>> BuildCallGraph(
        IReadOnlyList<MethodDefinition> methods)
    {
        return CallGraph.Build(methods).Edges;
    }
}
