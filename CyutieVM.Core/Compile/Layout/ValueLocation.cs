namespace CyutieVM.Core.Compile.Layout;

/// <summary>Represents one argument's or return value's home: a physical register or a frame cell.</summary>
internal readonly struct ValueLocation : IEquatable<ValueLocation>
{
    public LocationKind Kind { get; }

    /// <summary>Gets the physical register of a <see cref="LocationKind.Register" /> location.</summary>
    public byte Register { get; }

    /// <summary>Gets the FP-relative offset of a frame slot location.</summary>
    public int Offset { get; }

    private ValueLocation(LocationKind kind, byte register, int offset)
    {
        Kind = kind;
        Register = register;
        Offset = offset;
    }

    public static ValueLocation Reg(byte register)
    {
        return new ValueLocation(LocationKind.Register, register, 0);
    }

    public static ValueLocation Slot(int offsetFromFramePointer)
    {
        return new ValueLocation(LocationKind.FrameSlot, 0, offsetFromFramePointer);
    }

    public bool Equals(ValueLocation other)
    {
        return Kind == other.Kind && Register == other.Register && Offset == other.Offset;
    }

    public override bool Equals(object? obj)
    {
        return obj is ValueLocation other && Equals(other);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Kind, Register, Offset);
    }

    public override string ToString()
    {
        return Kind == LocationKind.Register ? $"R{Register}" : $"[FP+{Offset}]";
    }
}
