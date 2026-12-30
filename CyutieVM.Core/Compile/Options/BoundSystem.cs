namespace CyutieVM.Core;

/// <summary>Specifies the x64 system an artifact is strictly bound to.</summary>
public enum BoundSystem
{
    /// <summary>The artifact is not bound and runs wherever .NET does.</summary>
    None,

    /// <summary>It runs on Linux only.</summary>
    Linux,

    /// <summary>It runs on Windows only.</summary>
    Windows
}
