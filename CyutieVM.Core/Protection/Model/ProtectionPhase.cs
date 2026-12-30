namespace CyutieVM.Core.Protection.Model;

/// <summary>What a protection acts on.</summary>
public enum ProtectionPhase
{
    /// <summary>Rewrites the program before anything reads a body.</summary>
    Program,

    /// <summary>Rewrites the copy of the runtime a build injects.</summary>
    Runtime
}
