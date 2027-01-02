namespace CyutieVM.Core.Compile.Options;

/// <summary>Splits a list of full method signatures.</summary>
internal static class SignatureList
{
    /// <summary>Returns the signatures between the commas that are in no brackets.</summary>
    public static IReadOnlyList<string> Split(string list)
    {
        List<string> signatures = [];
        var depth = 0;
        var start = 0;
        for (var at = 0; at < list.Length; at++)
            switch (list[at])
            {
                case '(' or '<' or '[':
                    depth++;
                    break;
                case ')' or '>' or ']':
                    depth--;
                    break;
                case ',' when depth == 0:
                    signatures.Add(list[start..at]);
                    start = at + 1;
                    break;
            }

        signatures.Add(list[start..]);

        return [.. signatures.Select(Spaced).Where(signature => signature.Length > 0)];
    }

    // A full name has one space behind each comma.
    private static string Spaced(string signature)
    {
        return string.Join(", ", signature.Split(',', StringSplitOptions.TrimEntries));
    }
}
