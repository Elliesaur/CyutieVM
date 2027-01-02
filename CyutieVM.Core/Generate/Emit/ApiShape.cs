using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Describes an engine type that implements one interface a framework calls.</summary>
internal sealed class ApiShape
{
    public ApiShape(
        string name,
        IReadOnlyList<MeaningType> held,
        IReadOnlyList<ApiMethod> members)
    {
        if (name.Length == 0) throw new ArgumentException("A face declares its name.", nameof(name));

        foreach (var type in held)
            if (type is null)
                throw new ArgumentException("A value of this face has no type.", nameof(held));

        if (members.Count != Shapes.Count)
            throw new ArgumentException(
                $"A face has {Shapes.Count} members and {members.Count} were declared.", nameof(members));

        Name = name;
        ValueTypes = held;
        Members = members;
    }

    /// <summary>Gets the members of a face in the order both targets declare them.</summary>
    public static IReadOnlyList<(string Name, MeaningType? Result, IReadOnlyList<MeaningType> Parameters)> Shapes
    {
        get;
    } =
    [
        ("carriesOn", null, []),
        ("takesTheMachine", null, [MeaningType.Reference])
    ];

    public string Name { get; }

    /// <summary>Gets the types of the values in one instance of this face. Every member receives them first.</summary>
    public IReadOnlyList<MeaningType> ValueTypes { get; }

    /// <summary>Gets the members in the order <see cref="Shapes" /> lists them.</summary>
    public IReadOnlyList<ApiMethod> Members { get; }

    public void AssertContains(IReadOnlyList<MeaningValue> held)
    {
        if (held.Count != ValueTypes.Count)
            throw new EmissionException(
                $"{this} contains {ValueTypes.Count} values and this instance has {held.Count}.");

        for (var at = 0; at < held.Count; at++)
        {
            if (held[at] is null)
                throw new ArgumentException($"The value at position {at} is null.", nameof(held));

            if (!ValueTypes[at].Accepts(held[at].Type))
                throw new EmissionException(
                    $"{this} contains another type than the value given at position {at}.");
        }
    }

    public override string ToString()
    {
        return $"the face '{Name}'";
    }
}
