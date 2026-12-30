namespace CyutieVM.Core;

/// <summary>Specifies which engine an artifact contains.</summary>
public enum EngineChoice
{
    /// <summary>The written runtime cloned into the artifact.</summary>
    Bench,

    /// <summary>An engine generated from this build's description.</summary>
    Generated
}
