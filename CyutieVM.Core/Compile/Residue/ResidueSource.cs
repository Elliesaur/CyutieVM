namespace CyutieVM.Core.Compile.Residue;

/// <summary>One thing a method reads and does not compute.</summary>
internal readonly record struct ResidueSource(ResidueSourceKind Kind, int Block, int Id)
{
    public bool IsInput => Kind is ResidueSourceKind.Argument or ResidueSourceKind.HostCall;
}
