namespace CyutieVM.Core.Compile.Calls;

/// <summary>The target of a host call.</summary>
internal enum HostCallKind
{
    /// <summary>
    ///     The host keeps its objects in a table and would read an address from this machine as an index.
    /// </summary>
    Host = 0,

    /// <summary>
    ///     A method of this program at a level. Its image contains the caller's cells at the same offsets.
    /// </summary>
    Level
}
