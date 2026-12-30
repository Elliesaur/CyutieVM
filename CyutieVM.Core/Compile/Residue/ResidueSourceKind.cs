namespace CyutieVM.Core.Compile.Residue;

internal enum ResidueSourceKind
{
    Argument,

    /// <summary>A cell read from memory. It counts as a source apart from its address.</summary>
    Cell,

    HostCall,

    Callee,

    Fault
}
