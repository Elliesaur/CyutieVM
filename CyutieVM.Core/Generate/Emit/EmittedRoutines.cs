using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Reads the meaning of the routines an API emitted.</summary>
internal static class EmittedRoutines
{
    /// <summary>Reads one routine's program back. Throws if a form wrote no body for the routine.</summary>
    public static MeaningProgram Wrote(
        MeaningTarget level, Requirement requirement, string form, string routine)
    {
        foreach (var declared in level.Routines)
            if (string.Equals(declared.Name, routine, StringComparison.Ordinal))
                return level.Wrote(declared)
                       ?? throw new SelfCheckException(
                           $"The {requirement} form '{form}' declares '{routine}' and wrote no body for it.");

        throw new SelfCheckException(
            $"The {requirement} form '{form}' declares no routine called '{routine}'.");
    }
}
