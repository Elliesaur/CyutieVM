using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Front.Metadata;

/// <summary>A corlib scalar that fits in one cell.</summary>
internal sealed class CorLibScalar
{
    public required ElementType ElementType { get; init; }

    public required string FullName { get; init; }

    public required int Bits { get; init; }

    public required bool IsSigned { get; init; }

    public required bool IsFloat { get; init; }

    /// <summary>Gets whether the scalar is a native integer with the host's width.</summary>
    public required bool IsNative { get; init; }

    /// <summary>Gets whether the scalar is numeric. Booleans and characters are not.</summary>
    public required bool IsNumber { get; init; }

    public int Bytes => Bits / 8;

    /// <summary>Gets whether a load must narrow the cell value.</summary>
    public bool NarrowsOnLoad => !IsFloat && !IsNative && Bits < 64 && !(IsSigned && Bits == 32);

    public bool NarrowsOnStore => !IsFloat && !IsNative && Bits < 32;

    /// <summary>Gets whether a store must round to single precision.</summary>
    public bool RoundsOnStore => IsFloat && Bits == 32;
}
