using CyutieVM.Core.Values;

namespace CyutieVM.Core.Protection.Encoding;

/// <summary>Decides which literals a build may compute with.</summary>
internal static class BuildTimeLiterals
{
    /// <summary>Determines whether a literal's bits are the value the engine holds for it when it runs.</summary>
    public static bool HasValue(Value literal)
    {
        // A reference handle is only the index of a pool entry.
        return literal.Tag != ValueTag.Ref;
    }
}
