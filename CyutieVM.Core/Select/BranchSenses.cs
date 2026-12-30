using CyutieVM.Core.EGraph;

namespace CyutieVM.Core.Select;

internal static class BranchSenses
{
    public static IReadOnlyList<BranchSense> Outcomes { get; } =
        [BranchSense.Less, BranchSense.Equal, BranchSense.Greater];

    public static IReadOnlyList<BranchSense> All { get; } =
    [
        BranchSense.Less, BranchSense.Equal, BranchSense.Greater,
        BranchSense.LessOrEqual, BranchSense.NotEqual, BranchSense.GreaterOrEqual
    ];

    public static BranchSense Of(int cmpSelector)
    {
        return cmpSelector switch
        {
            CmpKind.Equal => BranchSense.Equal,
            CmpKind.Less => BranchSense.Less,
            CmpKind.Greater => BranchSense.Greater,
            _ => throw new NotSupportedException(
                $"Compare selector {cmpSelector} has no comparison and no branch decides on it.")
        };
    }

    public static BranchSense Negated(BranchSense sense)
    {
        return sense ^ BranchSense.Always;
    }

    public static string NameOf(BranchSense sense)
    {
        return sense switch
        {
            BranchSense.Never => "never",
            BranchSense.Less => "less",
            BranchSense.Equal => "equal",
            BranchSense.LessOrEqual => "less or equal",
            BranchSense.Greater => "greater",
            BranchSense.NotEqual => "not equal",
            BranchSense.GreaterOrEqual => "greater or equal",
            BranchSense.Always => "always",
            _ => sense.ToString()
        };
    }

    public static bool FiresOn(BranchSense sense, BranchSense outcome)
    {
        return (sense & outcome) != 0;
    }
}
