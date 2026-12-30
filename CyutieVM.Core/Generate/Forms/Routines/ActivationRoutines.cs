namespace CyutieVM.Core.Generate.Forms.Routines;

/// <summary>Names the positions of the routines an Activation form publishes over its records.</summary>
internal static class ActivationRoutines
{
    public const int Enter = 0;

    /// <summary>The routine that stores one input in the new record.</summary>
    public const int PassInput = 1;

    /// <summary>The routine that reads one input of the running activation.</summary>
    public const int TakeInput = 2;

    /// <summary>The routine that moves control to the start of a program.</summary>
    public const int Begin = 3;

    public const int SetResult = 4;

    public const int Leave = 5;

    /// <summary>The routine that reads the result of the activation that just returned.</summary>
    public const int TakeResult = 6;
}
