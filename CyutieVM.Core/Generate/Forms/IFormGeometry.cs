namespace CyutieVM.Core.Generate.Forms;

/// <summary>The geometry of the engine a build targets.</summary>
internal interface IFormGeometry
{
    /// <summary>Gets the offset in an instance's own run of the value a type test reads.</summary>
    int TagOffset { get; }

    /// <summary>Gets the offset of the boxed value's interior. It follows <see cref="TagOffset" />.</summary>
    int BoxedValuePlace { get; }

    /// <summary>Gets the number of locations in a boxed value with one interior value.</summary>
    int BoxedSize { get; }

    int TypedRefPointerPlace { get; }

    int TypedRefTokenPlace { get; }

    int TypedRefSize { get; }

    /// <summary>Gets the offset in an object's own run of the mask it is raised under.</summary>
    int RaiseMaskPlace { get; }

    int ArrayLengthPlace { get; }

    int ArrayElementBase { get; }

    /// <summary>Gets the cell a thread bumps to take a run of the dynamic class.</summary>
    int HeapCursorCell { get; }

    /// <summary>Gets the cell that a bump may not pass.</summary>
    int HeapLimitCell { get; }

    int ConstantClassOrigin { get; }

    /// <summary>Gets the number of locations in the band a method spills into.</summary>
    int SpillSlots { get; }

    int SpillBasePlace { get; }

    /// <summary>Returns the value a type test compares against.</summary>
    long KeyOf(int type);

    /// <summary>Returns the value an instance of one type stores for a type test to read.</summary>
    long TagFor(int type);

    /// <summary>Gets whether <see cref="QuestionFor" /> has a test for any types.</summary>
    bool HasQuestions { get; }

    /// <summary>Returns the test exactly these types pass or null if a test has to compare with each of them.</summary>
    // Only an object that stores a type's value may be tested. Any other value can pass by accident.
    TypeQuestion? QuestionFor(IReadOnlyList<int> types);

    /// <summary>Gets the value <see cref="TagFor" /> returns for each type numbered so far.</summary>
    IReadOnlyCollection<long> Tags { get; }

    int DispatchPlace(int slot);
}
