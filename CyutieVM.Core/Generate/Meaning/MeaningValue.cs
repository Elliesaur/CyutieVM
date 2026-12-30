namespace CyutieVM.Core.Generate.Meaning;

/// <summary>Represents one value a program computes or reads.</summary>
internal sealed class MeaningValue
{
    public MeaningValue(int id, LifetimeClass lifetime, MeaningType type)
    {
        if (lifetime is LifetimeClass.Constant)
            throw new ArgumentException(
                "A constant already has a fixed number and this overload does not take one.", nameof(lifetime));

        Id = id;
        Lifetime = lifetime;
        Type = type;
    }

    public MeaningValue(int id, MeaningType type, long bits)
    {
        Id = id;
        Lifetime = LifetimeClass.Constant;
        Type = type;
        if (type.IsReference && bits != 0)
            throw new ArgumentOutOfRangeException(
                nameof(bits), bits, "The only constant reference a compile supports is zero.");

        Bits = bits;
    }

    public int Id { get; }
    public LifetimeClass Lifetime { get; }
    public MeaningType Type { get; }

    /// <summary>Gets the number of a constant. It is zero for a value the program writes.</summary>
    public long Bits { get; }

    public int? Program { get; private init; }

    /// <summary>Gets whether this value refers to a string in this build's own pool.</summary>
    public bool Pooled { get; private init; }

    /// <summary>Gets the position in the addressable run that this value is the address of or <c>null</c>.</summary>
    public int? Addressed { get; private init; }

    public static MeaningValue Pooling(int id, MeaningType type, long held)
    {
        return new MeaningValue(id, type, held) { Pooled = true };
    }

    public static MeaningValue Naming(int id, MeaningType type, int program)
    {
        if (program < 0)
            throw new ArgumentOutOfRangeException(
                nameof(program), program, "A program is named by its position in the program list.");

        return new MeaningValue(id, type, 0) { Program = program };
    }

    public static MeaningValue Addressing(int id, MeaningType type, int at)
    {
        if (at < 0)
            throw new ArgumentOutOfRangeException(
                nameof(at), at, "A position of the addressable run is counted from zero.");

        return new MeaningValue(id, type, 0) { Addressed = at };
    }
}
