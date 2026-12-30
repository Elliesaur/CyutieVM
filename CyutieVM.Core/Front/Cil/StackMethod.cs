using CyutieVM.Core.Front.ExceptionHandling;

namespace CyutieVM.Core.Front.Cil;

internal sealed class StackMethod
{
    public required string Name { get; init; }

    public required IReadOnlyList<StackInstruction> Body { get; init; }

    public required int LocalCount { get; init; }

    public required int ArgumentCount { get; init; }

    public IReadOnlyList<ExceptionRegion> Regions { get; init; } = [];
}
