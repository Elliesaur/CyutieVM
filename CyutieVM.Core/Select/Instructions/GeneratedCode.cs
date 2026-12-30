using CyutieVM.Core.Select.Fixups;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select.Instructions;

/// <summary>Contains one method's instructions and the fixups that still need addresses.</summary>
internal sealed class GeneratedCode
{
    public required Instruction[] Code { get; init; }

    public required IReadOnlyList<CallFixup> Fixups { get; init; }

    public IReadOnlyList<MethodAddressFixup> MethodAddresses { get; init; } = [];

    /// <summary>
    ///     Gets the handler block addresses that are patched to this method's base plus their local address.
    /// </summary>
    public IReadOnlyList<CodeAddressFixup> CodeAddresses { get; init; } = [];

    /// <summary>Gets one group per duplicated block with the method-local start of every copy.</summary>
    public IReadOnlyList<IReadOnlyList<int>> DispersedCopies { get; init; } = [];

    /// <summary>Gets the entry method's halt jumps. The list is empty for other methods.</summary>
    public IReadOnlyList<int> HaltJumpInstructionIndices { get; init; } = [];

    /// <summary>Gets each basic block's first instruction index in order from zero.</summary>
    public IReadOnlyList<int> BlockStarts { get; init; } = [0];

    public IReadOnlyList<int> AlwaysTakenJumps { get; init; } = [];

    /// <summary>Gets the conditional jumps that do not directly follow their intended flag setter.</summary>
    public IReadOnlyList<(int Jump, int Setter)> FlagAdjacencyViolations { get; init; } = [];
}
