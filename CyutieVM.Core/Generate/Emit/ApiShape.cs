using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Describes an engine type that implements one interface a framework calls.</summary>
internal sealed class ApiShape
{
    public ApiShape(
        FrameworkInterface face,
        string name,
        IReadOnlyList<MeaningType> held,
        IReadOnlyList<ApiMethod> members)
    {
        if (name.Length == 0) throw new ArgumentException("A face declares its name.", nameof(name));

        foreach (var type in held)
            if (type is null)
                throw new ArgumentException("A value of this face has no type.", nameof(held));

        if (members.Count != Shapes(face).Count)
            throw new ArgumentException(
                $"The {face} face declares {Shapes(face).Count} members and {members.Count} were declared.",
                nameof(members));

        Face = face;
        Name = name;
        ValueTypes = held;
        Members = members;
    }

    /// <summary>Gets the integer type used for a framework's version token and flag value.</summary>
    public static MeaningType Token { get; } = new(16, true, false, false);

    public FrameworkInterface Face { get; }

    public string Name { get; }

    /// <summary>Gets the types of the values in one instance of this face. Every member receives them first.</summary>
    public IReadOnlyList<MeaningType> ValueTypes { get; }

    /// <summary>Gets the members in the order <see cref="Shapes" /> lists them.</summary>
    public IReadOnlyList<ApiMethod> Members { get; }

    /// <summary>Returns the members of one face in the order both targets declare them.</summary>
    public static IReadOnlyList<(string Name, MeaningType? Result, IReadOnlyList<MeaningType> Parameters)> Shapes(
        FrameworkInterface face)
    {
        return face switch
        {
            FrameworkInterface.Resumption =>
            [
                ("carriesOn", null, []),
                ("takesTheMachine", null, [MeaningType.Reference])
            ],
            FrameworkInterface.Completion =>
            [
                ("answers", MeaningType.Reference, [Token]),
                ("reportsStatus", Token, [Token]),
                ("subscribes", null, [MeaningType.Reference, MeaningType.Reference, Token, Token]),
                ("answersNothing", null, [Token])
            ],
            _ => throw new EmissionException($"No framework face is called {face}.")
        };
    }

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
        return $"the {Face} face '{Name}'";
    }
}
