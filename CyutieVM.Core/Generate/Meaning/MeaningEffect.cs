namespace CyutieVM.Core.Generate.Meaning;

/// <summary>Identifies what an operation does.</summary>
internal enum MeaningEffect
{
    Add,
    Subtract,
    Multiply,
    Divide,
    Remainder,
    And,
    Or,
    Xor,
    Complement,
    ShiftLeft,
    ShiftRight,

    Compare,

    Select,

    Read,

    Write,

    /// <summary>Allocates a dynamic value that outlives the activation.</summary>
    Allocate,

    Release,

    /// <summary>Invokes a part of the program and waits for it to return.</summary>
    Invoke,

    Return,

    /// <summary>Calls the host and converts every value in both directions.</summary>
    Cross,

    Raise,

    /// <summary>Accepts a fault that unwound to this receiver.</summary>
    Accept,

    Suspend,

    Resume,

    Convert,

    /// <summary>Returns a distinction the source language requires such as one type against another.</summary>
    Distinguish,

    /// <summary>Makes something usable that was staged until a condition became true.</summary>
    Ready,

    /// <summary>Enters a region whose obligations are fulfilled if the activation is discarded.</summary>
    Enter,

    /// <summary>Leaves a region entered earlier and completes its remaining work.</summary>
    Leave,

    /// <summary>Saves one part of the fault that unwound into a region's run for the leave that ends it.</summary>
    Hold
}
