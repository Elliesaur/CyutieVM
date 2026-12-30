namespace CyutieVM.Core.Generate.Requirements;

/// <summary>Describes the run of storage that one activation provides for a program to point into.</summary>
internal static class AddressableRun
{
    /// <summary>The number of positions every bound is sized by when no method of the build points into more.</summary>
    public const int Positions = 64;

    /// <summary>The largest number of positions of the run one activation may point into.</summary>
    public const int Most = 1024;

    /// <summary>The share of the room above its floor that a form may use for the run activations point into.</summary>
    public const int Share = 4;

    public static int Sizing(int stated)
    {
        return stated == 0 ? 0 : Math.Max(Positions, stated);
    }
}
