using CyutieVM.Core.Compile.ExceptionHandling;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile;

internal sealed class CompiledMethod
{
    public required string Name { get; init; }

    public required Instruction[] Code { get; init; }

    public required HandlerTable Handlers { get; init; }

    /// <summary>
    ///     Gets the first instruction index of each basic block in <see cref="Code" /> in ascending order. The first is
    ///     zero.
    /// </summary>
    public IReadOnlyList<int> BlockStarts { get; init; } = [0];

    /// <summary>
    ///     Gets every address in <see cref="Code" /> reachable through a register. A <c>null</c> list means they were
    ///     not enumerated.
    /// </summary>
    public IReadOnlyList<int>? IndirectEntryPoints { get; init; }

    /// <summary>
    ///     Gets the addresses of the jumps that are always taken. A <c>null</c> list means they were not recorded.
    /// </summary>
    public IReadOnlyList<int>? AlwaysTakenJumps { get; init; }

    /// <summary>Gets the positions of the copies of each duplicated block.</summary>
    public IReadOnlyList<IReadOnlyList<int>> DispersedCopies { get; init; } = [];
}
