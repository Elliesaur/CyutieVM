namespace CyutieVM.Core.Generate.Forms.Routines;

/// <summary>Names the positions of the routines a Suspension form publishes.</summary>
internal static class SuspensionRoutines
{
    /// <summary>The routine that makes a suspension at a position.</summary>
    public const int Stop = 0;

    public const int Save = 1;

    public const int Recover = 2;

    public const int SaveReference = 3;

    public const int RecoverReference = 4;

    public const int Resume = 5;

    public const int Free = 6;

    /// <summary>The routine that returns the object that resumes a suspension.</summary>
    public const int Resumption = 7;

    /// <summary>The routine that returns the object that reports a completion.</summary>
    public const int Completion = 8;
}
