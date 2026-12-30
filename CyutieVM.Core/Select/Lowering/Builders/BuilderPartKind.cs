namespace CyutieVM.Core.Select.Lowering.Builders;

internal enum BuilderPartKind
{
    /// <summary>Characters resolved at compile time.</summary>
    Settled,

    Literal,

    Character,

    /// <summary>Five cells whose length is five less the boolean value.</summary>
    Truth,

    /// <summary>As many cells as a whole number's widest text. The run writes only what it needs.</summary>
    Number
}
