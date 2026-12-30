namespace CyutieVM.Core.Crypto.Watermark;

/// <summary>Identifies one diversifiable site. It is stable across rebuilds of one mark.</summary>
internal readonly record struct SiteId(int MethodProgramIndex, int NodeOrdinal)
{
    public override string ToString()
    {
        return $"{MethodProgramIndex}#{NodeOrdinal}";
    }
}
