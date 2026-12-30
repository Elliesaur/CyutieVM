using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Select.Lowering;

namespace CyutieVM.Core.Compile.Shaping.Blocks;

/// <summary>Adds an opaque branch to a program's own bodies before anything lifts them.</summary>
internal static class ProgramBranchHardening
{
    public static IReadOnlyCollection<MethodDefinition> Apply(
        ModuleDefinition module,
        KeySchedule keys,
        int depth,
        IReadOnlySet<MethodDefinition> levelled,
        bool chosen,
        bool identities)
    {
        // A whole program at a level runs every body inside an interpreter. An added branch would cost too much there.
        if (depth > 0 || !identities) return [];

        List<MethodDefinition> bodies = [];
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
            if (!levelled.Contains(method) && !BlockLowerer.IsSimpleLeafShape(method, out _))
                bodies.Add(method);

        return new HashSet<MethodDefinition>(
            RuntimeBranchHardener.HardenMethods(bodies, keys, RuntimeBranchHardener.Program, chosen, true),
            ReferenceEqualityComparer.Instance);
    }
}
