namespace CyutieVM.Core.Generate.Meaning;

/// <summary>Describes what a value is with no encoding chosen.</summary>
internal sealed record MeaningType
{
    public MeaningType(int bits, bool isSigned, bool isReference, bool isFloating)
    {
        if (isReference && bits != 0)
            throw new ArgumentOutOfRangeException(nameof(bits), bits, "A reference has no width.");
        if (!isReference && bits <= 0)
            throw new ArgumentOutOfRangeException(nameof(bits), bits, "A value is at least one bit wide.");
        if (isReference && isSigned)
            throw new ArgumentException("A reference has no sign.", nameof(isSigned));
        if (isReference && isFloating)
            throw new ArgumentException("A reference is not floating point.", nameof(isFloating));
        if (isFloating && bits is not (32 or 64))
            throw new ArgumentOutOfRangeException(
                nameof(bits), bits, "A floating point value is 32 or 64 bits wide.");

        Bits = bits;
        IsSigned = isSigned;
        IsReference = isReference;
        IsFloating = isFloating;
    }

    public static MeaningType Flag { get; } = new(1, false, false, false);

    /// <summary>Gets the type of a reference whose contents the engine does not describe.</summary>
    public static MeaningType Reference { get; } = new(0, false, true, false);

    public int Bits { get; }

    public bool IsSigned { get; }

    public bool IsReference { get; }

    public bool IsFloating { get; }

    /// <summary>Determines whether a value of another type can be stored where one of this type is.</summary>
    public bool Accepts(MeaningType other)
    {
        return Bits == other.Bits && IsFloating == other.IsFloating && IsReference == other.IsReference;
    }
}
