namespace CyutieVM.Core.Generate.Forms.Routines;

/// <summary>Names the positions of the routines a Readiness form publishes over its stages.</summary>
internal static class ReadinessRoutines
{
    public const int Prepare = 0;

    public const int IsReady = 1;

    /// <summary>The routine that binds a key to a stage.</summary>
    public const int Bind = 2;
}
