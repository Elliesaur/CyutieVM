using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Names the facts <see cref="RuntimeFacts" /> asks for.</summary>
internal enum RuntimeFact
{
    Data,
    Array,
    Body,
    String,
    Member,
    Identifier,
    Attribute,
    Default,
    Import,
    Flags,
    Layout,
    Order,
    Version,
    Resources
}
