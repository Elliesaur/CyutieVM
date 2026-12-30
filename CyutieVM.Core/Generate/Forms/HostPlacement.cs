namespace CyutieVM.Core.Generate.Forms;

/// <summary>Describes where one value lives as a class and a locating value.</summary>
internal sealed class HostPlacement
{
    public HostPlacement(long where, long at)
    {
        Where = where;
        At = at;
    }

    /// <summary>
    ///     Gets the class that contains the value or the class that marks <see cref="At" /> as the value itself.
    /// </summary>
    public long Where { get; }

    /// <summary>Gets a position in that class or the value's own bits.</summary>
    public long At { get; }
}
