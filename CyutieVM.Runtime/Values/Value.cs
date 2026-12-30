using System.Runtime.InteropServices;

namespace CyutieVM.Core.Values;

/// <summary>Represents the only datatype of this machine as a blittable tagged union.</summary>
[StructLayout(LayoutKind.Explicit, Size = 16)]
public readonly struct Value : IEquatable<Value>
{
    [FieldOffset(0)] private readonly long _i64;
    [FieldOffset(0)] private readonly double _f64;

    private Value(long bits, ValueTag tag)
    {
        _f64 = default;
        _i64 = bits;
        Tag = tag;
    }

    private Value(double bits, ValueTag tag)
    {
        _i64 = default;
        _f64 = bits;
        Tag = tag;
    }

    /// <summary>Gets the tag discriminating this value's payload.</summary>
    [field: FieldOffset(8)]
    public ValueTag Tag { get; }

    /// <summary>Creates an integer value.</summary>
    /// <param name="v">The integer payload.</param>
    /// <returns>A value tagged <see cref="ValueTag.I64" />.</returns>
    public static Value I64(long v)
    {
        return new Value(v, ValueTag.I64);
    }

    /// <summary>Creates a floating point value.</summary>
    /// <param name="v">The floating point payload.</param>
    /// <returns>A value tagged <see cref="ValueTag.F64" />.</returns>
    public static Value F64(double v)
    {
        return new Value(v, ValueTag.F64);
    }

    /// <summary>Creates a reference value from an address or handle.</summary>
    /// <param name="addressOrHandle">The heap address or interop handle.</param>
    /// <returns>A value tagged <see cref="ValueTag.Ref" />.</returns>
    public static Value Ref(long addressOrHandle)
    {
        return new Value(addressOrHandle, ValueTag.Ref);
    }

    /// <summary>Creates a value from raw payload bits under a given tag.</summary>
    /// <param name="bits">The payload bits that the tag interprets.</param>
    /// <param name="tag">The tag to assign.</param>
    /// <returns>A value with those bits and that tag.</returns>
    public static Value FromBits(long bits, ValueTag tag)
    {
        return new Value(bits, tag);
    }

    /// <summary>Gets the integer zero that register R0 always contains.</summary>
    public static Value Zero => I64(0);

    /// <summary>Reads the payload as an integer whatever the tag is.</summary>
    /// <returns>The payload bits interpreted as a signed integer.</returns>
    public long AsI64()
    {
        return _i64;
    }

    /// <summary>Reads the payload as a double whatever the tag is.</summary>
    /// <returns>The payload bits interpreted as a double.</returns>
    public double AsF64()
    {
        return _f64;
    }

    /// <summary>Reads the payload as a reference address or handle.</summary>
    /// <returns>The payload bits interpreted as an address or handle.</returns>
    public long AsRef()
    {
        return _i64;
    }

    /// <summary>Gets the raw 64 payload bits.</summary>
    /// <returns>The raw payload bits.</returns>
    public long RawBits()
    {
        return _i64;
    }

    /// <inheritdoc />
    public bool Equals(Value other)
    {
        return Tag == other.Tag && _i64 == other._i64;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj)
    {
        return obj is Value v && Equals(v);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        return HashCode.Combine(Tag, _i64);
    }

#if VMGUARDS
        /// <inheritdoc />
        public override string ToString()
        {
            return Tag switch
            {
                ValueTag.I64 => $"i64:{_i64}",
                ValueTag.F64 => $"f64:{_f64}",
                ValueTag.Ref => $"ref:0x{_i64:x}",
                _ => $"?:{_i64}"
            };
        }
#endif

    /// <summary>Determines whether two values are equal.</summary>
    /// <param name="a">The first value.</param>
    /// <param name="b">The second value.</param>
    /// <returns><c>true</c> if the values have the same tag and payload bits.</returns>
    public static bool operator ==(Value a, Value b)
    {
        return a.Equals(b);
    }

    /// <summary>Determines whether two values are unequal.</summary>
    /// <param name="a">The first value.</param>
    /// <param name="b">The second value.</param>
    /// <returns><c>true</c> when the values differ in tag or payload bits.</returns>
    public static bool operator !=(Value a, Value b)
    {
        return !a.Equals(b);
    }
}
