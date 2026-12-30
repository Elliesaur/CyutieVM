namespace CyutieVM.Core.Generate.Providers.Store;

internal sealed class RegisterFileInfo
{
    public required IReadOnlyList<byte> Allocatable { get; init; }

    /// <summary>Gets the registers that are excluded from the pool because they are in use.</summary>
    public IReadOnlySet<byte> Withheld { get; init; } = new HashSet<byte>();

    /// <summary>
    /// Gets the highest register in which a caller places an argument. Null means a convention places the arguments and
    /// excludes their registers.
    /// </summary>
    public int? SeededArguments { get; init; }

    public int Cells { get; init; } = int.MaxValue;
}
