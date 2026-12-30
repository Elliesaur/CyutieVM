namespace CyutieVM.Core.Generate.Forms.Routines;

/// <summary>Names the positions of the routines an Identity form publishes.</summary>
internal static class IdentityRoutines
{
    /// <summary>The routine that turns an address into a reference.</summary>
    public const int Encode = 0;

    /// <summary>The routine that turns a reference into an address.</summary>
    public const int Decode = 1;

    public const int IsHostReference = 2;

    public const int HasSameType = 3;
}
