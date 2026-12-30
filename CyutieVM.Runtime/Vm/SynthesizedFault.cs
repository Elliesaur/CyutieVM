namespace CyutieVM.Core.Vm;

/// <summary>Identifies a fault the backend raises without a <c>throw</c> in the program.</summary>
public enum SynthesizedFault
{
    /// <summary>A division whose divisor was zero.</summary>
    DivideByZero = 0,

    /// <summary>A checked operation whose result did not fit.</summary>
    Overflow = 1,

    /// <summary>A dereference of the null handle.</summary>
    NullReference = 2,

    /// <summary>An array index outside the array's own length.</summary>
    IndexOutOfRange = 3,

    /// <summary>A cast whose operand was not of the target type.</summary>
    InvalidCast = 4,

    /// <summary>An allocation that would have run past this thread's own heap.</summary>
    OutOfMemory = 5
}
