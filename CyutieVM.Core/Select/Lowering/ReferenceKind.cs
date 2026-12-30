namespace CyutieVM.Core.Select.Lowering;

/// <summary>Specifies which of the two kinds of reference a value is in this VM.</summary>
internal enum ReferenceKind
{
    /// <summary>Either kind or no reference at all. It is the default and the only safe value.</summary>
    Unknown = 0,

    /// <summary>An index into the object table for a CLR object that the host owns.</summary>
    Handle,

    /// <summary>An address in this machine's memory of a dissolved object.</summary>
    Pointer
}
