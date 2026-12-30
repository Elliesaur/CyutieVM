namespace CyutieVM.Core;

/// <summary>Specifies where a build's instruction set comes from.</summary>
public enum InstructionSetSource
{
    /// <summary>The default set.</summary>
    Machine,

    /// <summary>The set chosen from this build's own seed.</summary>
    Chosen
}
