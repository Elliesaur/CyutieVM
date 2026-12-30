namespace CyutieVM.Core.Front.Text;

/// <summary>Reads, trims and pads lines as runs of characters to keep them from being framework strings.</summary>
internal static class TextMarshal
{
    /// <summary>Returns <c>null</c> if the input has ended and otherwise one line as characters.</summary>
    public static char[] ReadLine()
    {
        var line = System.Console.ReadLine();
        if (line is null) return null!;

        var run = new char[line.Length];
        for (var at = 0; at < run.Length; at++) run[at] = line[at];

        return run;
    }

    public static char[] TrimEnd(char[] run, char[] marks)
    {
        var count = run.Length;
        while (count > 0)
        {
            var at = 0;
            while (at < marks.Length && marks[at] != run[count - 1]) at++;
            if (at == marks.Length) break;

            count--;
        }

        return count == run.Length ? run : Truncate(run, count);
    }

    public static char[] PadRight(char[] run, int width, char filler)
    {
        if (run.Length >= width) return run;

        var padded = new char[width];
        for (var at = 0; at < run.Length; at++) padded[at] = run[at];
        for (var at = run.Length; at < width; at++) padded[at] = filler;

        return padded;
    }

    public static char[] Copy(char[] run)
    {
        var copy = new char[run.Length];
        for (var at = 0; at < copy.Length; at++) copy[at] = run[at];

        return copy;
    }

    /// <summary>Returns a copy of the characters. Null gives an empty run.</summary>
    public static char[] Spell(char[]? chars)
    {
        return chars is null ? Array.Empty<char>() : Copy(chars);
    }

    public static string Text(char[] run)
    {
        return run is null ? null! : new string(run);
    }

    public static char[] Run(string text)
    {
        if (text is null) return null!;

        var run = new char[text.Length];
        for (var at = 0; at < run.Length; at++) run[at] = text[at];

        return run;
    }

    public static string[] Texts(char[][] runs)
    {
        if (runs is null) return null!;

        var texts = new string[runs.Length];
        for (var at = 0; at < runs.Length; at++) texts[at] = Text(runs[at]);

        return texts;
    }

    public static char[][] Runs(string[] texts)
    {
        if (texts is null) return null!;

        var runs = new char[texts.Length][];
        for (var at = 0; at < texts.Length; at++) runs[at] = Run(texts[at]);

        return runs;
    }

    private static char[] Truncate(char[] run, int count)
    {
        var taken = new char[count];
        for (var at = 0; at < count; at++) taken[at] = run[at];

        return taken;
    }
}
