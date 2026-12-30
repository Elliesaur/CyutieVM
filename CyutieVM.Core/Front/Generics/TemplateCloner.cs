using AsmResolver.DotNet;
using AsmResolver.DotNet.Cloning;

namespace CyutieVM.Core.Front.Generics;

/// <summary>Copies this project's template types into a module under unused names.</summary>
internal static class TemplateCloner
{
    /// <summary>Returns the copies in the order of <c>templates</c>.</summary>
    public static IReadOnlyList<TypeDefinition> Clone(ModuleDefinition module, IReadOnlyList<Type> templates)
    {
        if (templates.Count == 0) return [];

        var source = ModuleDefinition.FromFile(templates[0].Assembly.Location);
        var cloner = new MemberCloner(module);
        List<TypeDefinition> originals = [];
        foreach (var template in templates)
        {
            var original = source.GetAllTypes().First(type => type.Name == template.Name);
            originals.Add(original);
            cloner.Include(original);
        }

        var result = cloner.Clone();
        HashSet<string> taken = [.. module.TopLevelTypes.Select(type => $"{type.Namespace}.{type.Name}")];
        List<TypeDefinition> clones = [];
        foreach (var original in originals)
        {
            var clone = (TypeDefinition)result.GetClonedMember(original);
            clone.Namespace = null;
            clone.Properties.Clear();
            Rename(clone, taken);
            module.TopLevelTypes.Add(clone);
            if (clone.MetadataToken.Rid == 0) module.TokenAllocator.AssignNextAvailableToken(clone);

            clones.Add(clone);
        }

        return clones;
    }

    private static void Rename(TypeDefinition clone, HashSet<string> taken)
    {
        var name = clone.Name?.ToString() ?? "Type";
        if (taken.Add($".{name}")) return;

        var tick = name.IndexOf('`');
        var stem = tick > 0 ? name[..tick] : name;
        var arity = tick > 0 ? name[tick..] : string.Empty;
        for (var serial = 1;; serial++)
        {
            var candidate = $"{stem}_{serial}{arity}";
            if (!taken.Add($".{candidate}")) continue;

            clone.Name = candidate;

            return;
        }
    }
}
