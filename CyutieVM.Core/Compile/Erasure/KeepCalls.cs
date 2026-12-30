using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Front.Metadata;

namespace CyutieVM.Core.Compile.Erasure;

/// <summary>Reads which virtualized methods code surviving erasure still reaches as CLR code.</summary>
internal static class KeepCalls
{
    /// <summary>
    ///     Returns the virtualized methods that surviving code reaches first in the order they were virtualized.
    /// </summary>
    public static IReadOnlyList<MethodDefinition> Of(
        ModuleDefinition module,
        IReadOnlyList<MethodDefinition> virtualized,
        IReadOnlyList<MethodDefinition> fallbacks,
        IReadOnlySet<MethodDefinition> entries,
        IReadOnlyList<TypeDefinition> kept,
        IReadOnlyList<TypeDefinition> detached)
    {
        List<(MethodDefinition Entry, CilMethodBody? Body)> setAside = [];
        foreach (var entry in entries)
        {
            setAside.Add((entry, entry.CilMethodBody));
            entry.CilMethodBody = null;
        }

        List<(TypeDefinition Type, int At)> takenOut = [];
        foreach (var type in detached)
        {
            var at = module.TopLevelTypes.IndexOf(type);
            if (at < 0) continue;

            takenOut.Add((type, at));
            module.TopLevelTypes.RemoveAt(at);
        }

        try
        {
            // Every fallback is passed as preserved to make sure nothing is renamed.
            var renaming = new FallbackRenaming(
                fallbacks, null, new HashSet<MethodDefinition>(fallbacks, ReferenceEqualityComparer.Instance));
            var retained = new RetainedReferences(renaming);
            foreach (var fallback in fallbacks) retained.WalkRetainedBody(fallback);
            foreach (var type in kept) retained.PinType(type);

            var plan = new ErasurePlan(module, virtualized, entries, retained, publishes: false);
            plan.Resolve();

            HashSet<MethodDefinition> survivors = new(ReferenceEqualityComparer.Instance);
            foreach (var method in virtualized)
                if (method.DeclaringType is { } declaring && method.CilMethodBody is not null
                                                          && !plan.WillRemove(method) && !entries.Contains(method)
                                                          && !RuntimeSource.IsCloned(declaring))
                    survivors.Add(method);

            return OutsideReachable(module, virtualized, survivors, plan);
        }
        finally
        {
            for (var at = takenOut.Count - 1; at >= 0; at--)
                module.TopLevelTypes.Insert(takenOut[at].At, takenOut[at].Type);

            foreach (var (entry, body) in setAside) entry.CilMethodBody = body;
        }
    }

    private static IReadOnlyList<MethodDefinition> OutsideReachable(
        ModuleDefinition module,
        IReadOnlyList<MethodDefinition> virtualized,
        IReadOnlySet<MethodDefinition> survivors,
        ErasurePlan plan)
    {
        HashSet<MethodDefinition> named = new(ReferenceEqualityComparer.Instance);
        HashSet<MethodDefinition> reachedFromOutside = new(ReferenceEqualityComparer.Instance);

        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body || plan.WillRemove(method)) continue;

            var outside = !survivors.Contains(method);
            foreach (var instruction in body.Instructions)
            {
                if (OwnDefinitions.FindMethod(instruction.Operand) is not { } target
                    || !survivors.Contains(target))
                    continue;

                named.Add(target);
                if (outside) reachedFromOutside.Add(target);
            }
        }

        List<MethodDefinition> frontier = [];
        foreach (var method in virtualized)
            if (survivors.Contains(method) && (reachedFromOutside.Contains(method) || !named.Contains(method)))
                frontier.Add(method);

        return frontier;
    }
}
