using AsmResolver.DotNet;
using CyutieVM.CommandLine;
using CyutieVM.Core;

namespace CyutieVM.Commands;

internal static class MemberFinder
{
    /// <summary>Returns <c>null</c> if no types or methods are named.</summary>
    public static IReadOnlySet<MethodDefinition>? Select(
        ModuleDefinition module, IReadOnlyList<string>? types, IReadOnlyList<string>? methods)
    {
        if (types is not null)
            return MethodSelection.OfTypes(module, [
                .. types.Select(name => FindType(module, name)
                                        ?? throw new CommandException($"this module declares no type named '{name}'."))
            ]);

        return methods is null
            ? null
            : MethodSelection.OfMethods(module, [.. methods.Select(name => FindMethod(module, name, "Type.Method"))]);
    }

    /// <summary>Each placement is written as <c>Type.Method=level</c>.</summary>
    public static IReadOnlyDictionary<MethodDefinition, int> FindPlacements(
        ModuleDefinition module, IReadOnlyList<string> placements)
    {
        Dictionary<MethodDefinition, int> found = new(ReferenceEqualityComparer.Instance);
        foreach (var placement in placements)
        {
            var at = placement.LastIndexOf('=');
            if (at < 0 || !int.TryParse(placement[(at + 1)..], out var level) || level < 1)
                throw new CommandException(
                    $"'{placement}' is not a valid placement. Use Type.Method=level with a level of one or more.");

            found[FindMethod(module, placement[..at], "Type.Method=level")] = level;
        }

        return found;
    }

    private static TypeDefinition? FindType(ModuleDefinition module, string name)
    {
        return module.GetAllTypes().FirstOrDefault(type => type.Name?.ToString() == name);
    }

    private static MethodDefinition FindMethod(ModuleDefinition module, string name, string syntax)
    {
        var dot = name.LastIndexOf('.');
        var type = dot < 0 ? null : FindType(module, name[..dot]);

        return type?.Methods.FirstOrDefault(method => method.Name?.ToString() == name[(dot + 1)..])
               ?? throw new CommandException($"this module declares no method named '{name}'; use {syntax}.");
    }
}
