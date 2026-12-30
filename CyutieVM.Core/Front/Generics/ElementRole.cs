namespace CyutieVM.Core.Front.Generics;

/// <summary>Names the roles an element can play.</summary>
internal enum ElementRole
{
    Comparer,

    Contract,

    Sequence,

    /// <summary>The element of a rebuilt framework collection or of a queried sequence.</summary>
    Collection,

    QueryResult,

    ArrayMembers,

    View
}
