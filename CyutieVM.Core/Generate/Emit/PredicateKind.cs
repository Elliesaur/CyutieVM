namespace CyutieVM.Core.Generate.Emit;

/// <summary>Describes what an edge's predicate relies on.</summary>
internal enum PredicateKind
{
    /// <summary>
    /// The exclusive or of two key values equals the exclusive or of the values the compile expects them to have.
    /// </summary>
    KeyWord,

    /// <summary>A chosen function of one key word equals a related key word.</summary>
    Correlated,

    /// <summary>A relation the engine maintains over its own locations.</summary>
    Invariant,

    /// <summary>A chosen form of an operator equals the operator for every pair of numbers.</summary>
    Identity
}
