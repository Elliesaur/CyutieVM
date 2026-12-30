namespace CyutieVM.Core.Compile.ParserTricks;

internal static class NameShape
{
    public static string Draw(string like, Random random)
    {
        return string.Concat(like.Select(letter => letter switch
        {
            >= '0' and <= '9' => (char)('0' + random.Next(10)),
            >= 'a' and <= 'f' => (char)('a' + random.Next(6)),
            >= 'g' and <= 'z' => (char)('g' + random.Next(20)),
            >= 'A' and <= 'Z' => (char)('A' + random.Next(26)),
            _ => letter
        }));
    }
}
