namespace CyutieVM.Core.Select.Lowering.Terminators;

internal abstract record BlockTerminator
{
    internal sealed record FallsThrough : BlockTerminator;

    internal sealed record Transfers(TailTransfer Transfer) : BlockTerminator;

    internal sealed record Rethrows : BlockTerminator;

    internal sealed record Raises(
        EGraph.EClassId? Value, long? Mask, EGraph.EClassId? MaskValue, string? Thrown)
        : BlockTerminator;

    internal sealed record Switches(EGraph.EClassId Index) : BlockTerminator;

    internal sealed record Returns(EGraph.EClassId? Value) : BlockTerminator;
}
