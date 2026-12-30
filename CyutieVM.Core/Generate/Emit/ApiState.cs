using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Describes state an API keeps for as long as the engine runs.</summary>
internal sealed class ApiState
{
    public ApiState(string name, MeaningType type, int? locations)
    {
        if (name.Length == 0) throw new ArgumentException("A state needs a name.", nameof(name));
        if (locations is < 1)
            throw new ArgumentOutOfRangeException(
                nameof(locations), locations, "A run contains at least one location.");

        Name = name;
        Type = type;
        Locations = locations;
    }

    public string Name { get; }

    public MeaningType Type { get; }

    /// <summary>Gets the number of locations. <c>null</c> means a single location addressed by name.</summary>
    public int? Locations { get; }

    public bool Addressed => Locations.HasValue;

    public void AssertAddressed(MeaningValue? at)
    {
        if (Addressed && at is null)
            throw new EmissionException($"{this} is addressed and a read or a write of it must declare which "
                + "location.");

        if (!Addressed && at is not null)
            throw new EmissionException($"{this} is one location and a read or a write of it cannot declare a "
                + "position.");

        if (at is not null && (at.Type.IsReference || at.Type.IsFloating))
            throw new EmissionException($"{this} is addressed by a whole number but this position is not one.");
    }

    public void AssertStorable(MeaningValue value)
    {
        if (Type.Accepts(value.Type)) return;

        throw new EmissionException($"{this} contains another type than the value written into it.");
    }

    public override string ToString()
    {
        return Addressed ? $"the run '{Name}'" : $"the location '{Name}'";
    }
}
