namespace CyutieVM.Core.Compile.Injection;

/// <summary>Builds names that form a picture when a decompiler sorts and shows them in order.</summary>
internal static class NameArt
{
    private const string Ordering = "bdghnopqu";

    private const int GlyphRows = 7;

    private const string InkU = "UUU";

    private const string GapU = "_____";

    private const string InkW = "WWWW";

    private const string GapW = "_________";

    private const string Between = "__";

    private static readonly string[] LetterU =
        ["X...X", "X...X", "X...X", "X...X", "X...X", "X...X", ".XXX."];

    private static readonly string[] LetterW =
        ["X...X", "X...X", "X...X", "X.X.X", "X.X.X", "XX.XX", ".X.X."];

    public static IReadOnlyList<string> Draw(int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), count, "A list cannot be negative.");

        if (count == 0) return [];

        var rows = Rows();
        var width = TokenWidth(count);
        var names = new string[count];
        for (var i = 0; i < count; i++)
            names[i] = Token(i, width) + rows[count == 1 ? 0 : i * (GlyphRows - 1) / (count - 1)];

        return names;
    }

    private static string[] Rows()
    {
        var rows = new string[GlyphRows];
        for (var y = 0; y < GlyphRows; y++)
        {
            var row = "";
            foreach (var (letter, ink, gap) in
                     new[] { (LetterU, InkU, GapU), (LetterW, InkW, GapW), (LetterU, InkU, GapU) })
            {
                if (row.Length > 0) row += Between;
                foreach (var cell in letter[y])
                    row += cell == 'X' ? ink : gap;
            }

            rows[y] = row;
        }

        return rows;
    }

    private static int TokenWidth(int count)
    {
        var width = 1;
        var reach = Ordering.Length;
        while (reach < count)
        {
            reach *= Ordering.Length;
            width++;
        }

        return width;
    }

    private static string Token(int index, int width)
    {
        var token = new char[width];
        for (var i = width - 1; i >= 0; i--)
        {
            token[i] = Ordering[index % Ordering.Length];
            index /= Ordering.Length;
        }

        return new string(token) + "_";
    }
}
