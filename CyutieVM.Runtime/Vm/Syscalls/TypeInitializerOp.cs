namespace CyutieVM.Core.Vm.Syscalls;

/// <summary>
///     The operations of the once-only type initializer protocol, of the atomic gate and of the random value of a run.
///     One is the first argument of the host call.
/// </summary>
public enum TypeInitializerOp
{
    /// <summary>Claims the right to run one type's initializer. Returns one to the caller that must run it.</summary>
    Begin = 0,

    /// <summary>Reports that the initializer this caller claimed has finished and releases the gate.</summary>
    End = 1,

    /// <summary>
    ///     Takes the gate that protects a read and a write of one value of the program's memory. It waits while another
    ///     thread holds the gate.
    /// </summary>
    Take = 2,

    /// <summary>Releases the atomic gate once.</summary>
    Give = 3,

    /// <summary>Returns the random value of this run.</summary>
    Draw = 4
}
