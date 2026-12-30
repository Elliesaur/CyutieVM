using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Chooses new names for members of a finished module that still have this compiler's names.</summary>
internal static class LateNames
{
    /// <summary>
    ///     Renames every member of the module that still has a name from this compiler and returns how many.
    /// </summary>
    public static int Draw(
        ModuleDefinition module, KeySchedule keys, InjectedNameStyle style,
        IReadOnlySet<MethodDefinition>? preserved = null)
    {
        List<TypeDefinition> types = [];
        List<FieldDefinition> fields = [];
        List<MethodDefinition> methods = [];
        HashSet<MethodDefinition> gathered = new(ReferenceEqualityComparer.Instance);

        foreach (var type in module.TopLevelTypes.Where(IsWritten).ToList())
            WriteNames(type, types, fields, methods, gathered);

        // Module declaration order makes two builds under one mark choose the same names.
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
            if (method.ImplementationMap is not null && IsRenameable(method) && gathered.Add(method))
                methods.Add(method);

        if (preserved is { Count: > 0 }) methods.RemoveAll(preserved.Contains);

        var names = RuntimeRenamer.EmittedNames(keys, "late", style);
        foreach (var type in types) type.Name = names();

        foreach (var field in fields) field.Name = names();

        foreach (var method in methods)
        {
            // The runtime binds the entry point name that is stored in its own row. A compiler may leave it to the
            // method's name. It is written out before the method is renamed.
            if (method.ImplementationMap is { } map) map.Name ??= method.Name;

            if (style != InjectedNameStyle.Traceable) method.Name = names();
        }

        return types.Count + fields.Count + methods.Count;
    }

    /// <summary>Determines whether a type is one this compiler wrote and names here.</summary>
    public static bool IsWritten(TypeDefinition type)
    {
        return type.Namespace is null
               && type.Name?.Value is { Length: > 0 } name
               && char.IsWhiteSpace(name[0]);
    }

    private static void WriteNames(
        TypeDefinition type,
        List<TypeDefinition> types,
        List<FieldDefinition> fields,
        List<MethodDefinition> methods,
        HashSet<MethodDefinition> gathered)
    {
        // A marked name is kept as the renamer keeps it. A tool could not find the published watermark's field if its
        // name were chosen anew in each build.
        if (!RuntimeRenamer.IsStableName(type.Name?.ToString())) types.Add(type);

        fields.AddRange(type.Fields.Where(field => !RuntimeRenamer.IsStableName(field.Name?.ToString())));
        foreach (var method in type.Methods)
            if (IsRenameable(method) && gathered.Add(method))
                methods.Add(method);

        foreach (var nested in type.NestedTypes) WriteNames(nested, types, fields, methods, gathered);
    }

    private static bool IsRenameable(MethodDefinition method)
    {
        return !method.IsConstructor
               && !method.IsRuntimeSpecialName
               && !method.IsVirtual
               && (method.ImplAttributes & MethodImplAttributes.CodeTypeMask) != MethodImplAttributes.Runtime;
    }
}
