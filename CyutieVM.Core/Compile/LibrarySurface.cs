using AsmResolver.DotNet;

namespace CyutieVM.Core.Compile;

/// <summary>The part of a library that other assemblies bind to by name.</summary>
internal sealed class LibrarySurface
{
    /// <summary>The most missing members that a refusal names.</summary>
    private const int MostNamed = 3;

    private readonly IReadOnlyList<string> _members;

    private LibrarySurface(IReadOnlyList<string> members)
    {
        _members = members;
    }

    /// <summary>Reads the public and protected members of a module's public types.</summary>
    public static LibrarySurface Of(ModuleDefinition module)
    {
        List<string> members = [];
        foreach (var type in module.GetAllTypes().Where(IsReached))
        {
            members.Add(type.FullName);
            members.AddRange(type.Methods
                .Where(method => method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly)
                .Select(method => method.FullName));
            members.AddRange(type.Fields
                .Where(field => field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly)
                .Select(field => field.FullName));
        }

        return new LibrarySurface(members);
    }

    /// <summary>Refuses a written module that lost a member. A program that uses it would fail to load it.</summary>
    public void AssertKept(ModuleDefinition written)
    {
        var kept = Of(written)._members.ToHashSet(StringComparer.Ordinal);
        List<string> missing = [.. _members.Where(member => !kept.Contains(member))];
        if (missing.Count == 0) return;

        var more = missing.Count > MostNamed ? $" and {missing.Count - MostNamed} more" : string.Empty;

        throw new NotSupportedException(
            $"The output would lose {missing.Count} of {_members.Count} public members of this library: "
            + $"{string.Join(", ", missing.Take(MostNamed).Select(member => $"'{member}'"))}{more}. A program that "
            + "uses them could not run. Only public static methods over numbers can be called from outside a protected "
            + "library so far.");
    }

    private static bool IsReached(TypeDefinition type)
    {
        return type.DeclaringType is { } outer
            ? (type.IsNestedPublic || type.IsNestedFamily || type.IsNestedFamilyOrAssembly) && IsReached(outer)
            : type.IsPublic;
    }
}
