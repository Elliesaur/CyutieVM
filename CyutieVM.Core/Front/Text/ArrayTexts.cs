namespace CyutieVM.Core.Front.Text;

/// <summary>Writes the text the framework would give for an array of a known type.</summary>
internal static class ArrayTexts
{
    /// <summary>Returns <c>null</c> for a null array and otherwise <c>name</c>.</summary>
    public static string? Of(object? array, string name)
    {
        return array is null ? null : name;
    }
}
