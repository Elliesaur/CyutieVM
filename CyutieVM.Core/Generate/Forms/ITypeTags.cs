namespace CyutieVM.Core.Generate.Forms;

/// <summary>The values the types of one program store when the form knows which of them belong together.</summary>
internal interface ITypeTags
{
    /// <summary>Gets everything the values depend on as text.</summary>
    string Print { get; }

    long KeyOf(int type, int number);

    long TagFor(int type, int number);

    /// <summary>Returns the test only the type of one number passes.</summary>
    TypeQuestion QuestionFor(int number);

    /// <summary>Returns the test exactly these types pass or null if the form has none.</summary>
    TypeQuestion? QuestionFor(IReadOnlyList<int> types);
}
