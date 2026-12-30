using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select;

/// <summary>Separates the identities that have names from the ones a build creates.</summary>
internal static class IdiomSpace
{
    private const int Width = 256;

    private static readonly int Highest = Enum.GetValues<Opcode>().Max(one => (int)one);

    public static Opcode FirstCreated => (Opcode)(Highest + 1);

    public static int CreatableCount => Width - Highest - 1;

    public static Opcode CreatedIdentity(int ordinal)
    {
        if (ordinal < 0 || ordinal >= CreatableCount)
            throw new ArgumentOutOfRangeException(
                nameof(ordinal),
                $"An identity is a byte. A build can create at most {CreatableCount} of them beside the {Highest + 1} "
                + "this writer names.");

        return (Opcode)(Highest + 1 + ordinal);
    }

    public static bool IsCreated(Opcode idiom)
    {
        return (int)idiom > Highest;
    }

    public static string ReportName(Opcode idiom)
    {
        return IsCreated(idiom) ? $"minted {(int)idiom}" : idiom.ToString();
    }
}
