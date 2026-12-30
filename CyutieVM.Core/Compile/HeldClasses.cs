using AsmResolver.DotNet;

namespace CyutieVM.Core.Compile;

/// <summary>Counts by origin the classes kept as CLR types for the host.</summary>
internal readonly record struct HeldClasses(int Written, int CompilerMade, int Added)
{
    /// <summary>Counts held classes against the types the input module declared before any rewrite.</summary>
    public static HeldClasses Of(IEnumerable<TypeDefinition> held, IReadOnlySet<TypeDefinition> written)
    {
        int declared = 0, made = 0, added = 0;
        foreach (var type in held)
        {
            if (!written.Contains(type)) added++;
            else if (IsCompilerMade(type)) made++;
            else declared++;
        }

        return new HeldClasses(declared, made, added);
    }

    // The C# compiler starts the names of generated types with an angle bracket and nests them in the class they serve.
    private static bool IsCompilerMade(TypeDefinition type)
    {
        for (TypeDefinition? level = type; level is not null; level = level.DeclaringType)
            if (level.Name?.ToString() is ['<', ..])
                return true;

        return false;
    }
}
