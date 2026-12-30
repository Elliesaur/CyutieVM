namespace CyutieVM.Core.Values;

/// <summary>Identifies the kind of payload stored in a <see cref="Value" />.</summary>
public enum ValueTag : byte
{
    /// <summary>64-bit signed integer payload.</summary>
    I64 = 0,

    /// <summary>64-bit IEEE-754 floating point payload.</summary>
    F64 = 1,

    /// <summary>Reference payload.</summary>
    Ref = 2
}
