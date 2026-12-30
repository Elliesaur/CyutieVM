using AsmResolver.DotNet;

namespace CyutieVM.Core;

/// <summary>Builds the set of methods a compile virtualizes.</summary>
public static class MethodSelection
{
    /// <summary>Selects every method of the module that has a body.</summary>
    /// <param name="module">The module to select from.</param>
    /// <returns>The selection.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="module" /> is <c>null</c>.</exception>
    public static IReadOnlySet<MethodDefinition> WholeModule(ModuleDefinition module)
    {
        if (module is null) throw new ArgumentNullException(nameof(module));

        return Close(module, module.GetAllTypes().SelectMany(type => type.Methods));
    }

    /// <summary>Selects every method of the named types.</summary>
    /// <param name="module">The module the types belong to.</param>
    /// <param name="types">The types whose methods are selected.</param>
    /// <returns>The selection.</returns>
    /// <exception cref="ArgumentNullException">Occurs when either argument is <c>null</c>.</exception>
    public static IReadOnlySet<MethodDefinition> OfTypes(
        ModuleDefinition module, IEnumerable<TypeDefinition> types)
    {
        if (module is null) throw new ArgumentNullException(nameof(module));
        if (types is null) throw new ArgumentNullException(nameof(types));

        return Close(module, types.SelectMany(type => type.Methods));
    }

    /// <summary>Selects exactly the named methods.</summary>
    /// <param name="module">The module the methods belong to.</param>
    /// <param name="methods">The methods to select.</param>
    /// <returns>The selection.</returns>
    /// <exception cref="ArgumentNullException">Occurs when either argument is <c>null</c>.</exception>
    public static IReadOnlySet<MethodDefinition> OfMethods(
        ModuleDefinition module, IEnumerable<MethodDefinition> methods)
    {
        if (module is null) throw new ArgumentNullException(nameof(module));
        if (methods is null) throw new ArgumentNullException(nameof(methods));

        return Close(module, methods);
    }

    private static IReadOnlySet<MethodDefinition> Close(
        ModuleDefinition module, IEnumerable<MethodDefinition> chosen)
    {
        var selection = new HashSet<MethodDefinition>(chosen, ReferenceEqualityComparer.Instance);
        if (module.ManagedEntryPointMethod is { } entry)
            selection.Add(entry);

        return selection;
    }
}
