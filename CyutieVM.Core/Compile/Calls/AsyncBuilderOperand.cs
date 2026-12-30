namespace CyutieVM.Core.Compile.Calls;

/// <summary>Describes how one operand of an async builder call is passed to the host.</summary>
internal enum AsyncBuilderOperand
{
    /// <summary>Passed as in any other call.</summary>
    Ordinary,

    /// <summary>A state machine allocated by the blob. It is passed as its object and its resumption.</summary>
    StateMachine,

    /// <summary>A framework value stored by the host and passed as its handle.</summary>
    HostValue
}
