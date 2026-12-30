namespace CyutieVM.Core.Select.Fixups;

/// <summary>
///     The address fixups of one call site as instruction indices relative to its method. They are resolved once every
///     method has its base address.
/// </summary>
internal readonly record struct CallFixup(
    int RaInstructionIndex,
    int JumpInstructionIndex,
    int CalleeMethodIndex,
    int LocalReturnIndex,
    bool Indirect = false);
