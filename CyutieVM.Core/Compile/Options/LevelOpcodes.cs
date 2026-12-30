namespace CyutieVM.Core;

/// <summary>Specifies how a build's containers store their opcodes.</summary>
public enum LevelOpcodes
{
    /// <summary>Encoded per slot. The body that reads a container resolves them.</summary>
    Encoded,

    /// <summary>Left as compiled.</summary>
    Canonical
}
