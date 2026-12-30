namespace CyutieVM.Core;

/// <summary>
///     Specifies how much an artifact reads about its process and how much data an instrumented run corrupts.
/// </summary>
public enum AntiDebugLevel
{
    /// <summary>Nothing is read and no value can anti-debug.</summary>
    Off,

    /// <summary>Reads at the entry and at a few cold sites. A few values anti-debug.</summary>
    Light,

    /// <summary>Reads at more cold sites and lets more values anti-debug.</summary>
    Normal,

    /// <summary>Reads at many sites every sixteenth call once warm. Many values anti-debug.</summary>
    Heavy
}
