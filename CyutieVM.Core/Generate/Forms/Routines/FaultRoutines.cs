namespace CyutieVM.Core.Generate.Forms.Routines;

/// <summary>Names the positions of the routines a Faults form publishes.</summary>
internal static class FaultRoutines
{
    public const int Raise = 0;

    /// <summary>The routine that tells whether a clause accepts a fault.</summary>
    public const int Accepts = 1;

    /// <summary>The routine that clears the fault a handler finished with.</summary>
    public const int Clear = 2;

    /// <summary>The routine that raises a fault the host threw.</summary>
    public const int Escape = 3;

    /// <summary>The routine that records a pending finally.</summary>
    public const int Record = 4;

    /// <summary>The routine that returns the value identifying the current fault.</summary>
    public const int Carrier = 5;

    public const int InFlight = 6;

    /// <summary>The routine that continues after a finally.</summary>
    public const int Continue = 7;

    public const int Unwinding = 8;

    /// <summary>The routine that ends the unwinding.</summary>
    public const int Leave = 9;
}
