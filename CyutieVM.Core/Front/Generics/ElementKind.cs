namespace CyutieVM.Core.Front.Generics;

/// <summary>Names the kinds of element the host cannot hold.</summary>
internal enum ElementKind
{
    Struct,

    OwnedTuple,

    /// <summary>A delegate type the program makes instances of.</summary>
    Delegate,

    Grouping,

    /// <summary>An array that the engine may have made and the host cannot read.</summary>
    Array,

    Class
}
