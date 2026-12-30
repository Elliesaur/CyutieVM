using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Compile.ParserTricks.Bodies;

/// <summary>Provides where the clauses of a table of handlers lie.</summary>
internal static class ClauseShape
{
    private const int FatClause = 24;
    private const int TinyClause = 12;

    public static int SizeOf(CilExtraSection section)
    {
        return section.IsFat ? FatClause : TinyClause;
    }

    public static IEnumerable<int> Places(CilExtraSection section)
    {
        for (var at = 0; at + SizeOf(section) <= section.Data.Length; at += SizeOf(section)) yield return at;
    }
}
