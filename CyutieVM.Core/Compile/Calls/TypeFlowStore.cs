using AsmResolver.DotNet;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>A write to an instance field and the concrete type of the value.</summary>
internal sealed class TypeFlowStore
{
    public TypeFlowStore(FieldDefinition field, int? typeId)
    {
        Field = field;
        TypeId = typeId;
    }

    public FieldDefinition Field { get; }

    public int? TypeId { get; }
}
