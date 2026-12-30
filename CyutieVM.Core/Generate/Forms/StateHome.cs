namespace CyutieVM.Core.Generate.Forms;

/// <summary>Specifies where an engine keeps the locations its readers declare.</summary>
internal enum StateHome
{
    Statics,

    /// <summary>
    ///     Keeps the locations in the fields of one object that the entry creates and passes to every routine.
    /// </summary>
    Object,

    Split
}
