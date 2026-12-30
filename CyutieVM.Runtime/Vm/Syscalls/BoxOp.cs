namespace CyutieVM.Core.Vm.Syscalls;

/// <summary>The direction of a framework value passed as the third argument of <c>BoxFramework</c>.</summary>
public enum BoxOp
{
    /// <summary>Creates a host box for the value the caller passes.</summary>
    Make = 0,

    /// <summary>Reads the value in a host box.</summary>
    Read = 1
}
