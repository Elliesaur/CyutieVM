namespace CyutieVM.Core.Compile.Injection;

/// <summary>Builds the name that a chosen value gives a member of a protected module.</summary>
internal static class WordName
{
    public static string Of(ulong word)
    {
        return $"{(char)('a' + (int)(word % 26))}{(char)('a' + (int)(word / 26 % 26))}{word >> 16:x12}";
    }
}
