using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Front.Metadata;

namespace CyutieVM.Core.Compile;

/// <summary>Determines which of a module's methods are entries.</summary>
internal static class LibraryEntries
{
    /// <summary>
    ///     Gets the preserved methods and the selected methods that unselected code calls. Their bodies become
    ///     wrappers.
    /// </summary>
    public static List<MethodDefinition> WrapperCandidates(
        ModuleDefinition module, IReadOnlySet<MethodDefinition> preserved,
        IReadOnlySet<MethodDefinition>? selectedMethods)
    {
        var candidates = new List<MethodDefinition>();
        var seen = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);

        bool Selected(MethodDefinition method)
        {
            return selectedMethods is not { } selected || selected.Contains(method);
        }

        // Preserved members are entries even when nothing in the module calls them.
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
            if (preserved.Contains(method) && Selected(method) && EntryWrapperEmitter.CanWrap(method)
                && seen.Add(method))
                candidates.Add(method);

        if (selectedMethods is not { } selection) return candidates;

        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (selection.Contains(method) || method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
            {
                if (OwnDefinitions.FindMethod(instruction.Operand) is not { } target)
                    continue;
                if (!selection.Contains(target) || !EntryWrapperEmitter.CanWrap(target)) continue;
                if (seen.Add(target))
                    candidates.Add(target);
            }
        }

        return candidates;
    }

    /// <summary>Gets the members outside code binds to by name.</summary>
    public static IReadOnlySet<MethodDefinition> ResolvePreserved(
        ModuleDefinition module, bool isLibrary, IReadOnlySet<MethodDefinition>? preservedMethods)
    {
        if (preservedMethods is { } requested)
            return requested;
        if (!isLibrary)
            return new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);

        var surface = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
        foreach (var type in module.GetAllTypes())
        {
            if (!type.IsPublic && !type.IsNestedPublic && !type.IsNestedFamily) continue;
            foreach (var method in type.Methods)
                if (method.IsPublic || method.IsFamily)
                    surface.Add(method);
        }

        return surface;
    }
}
