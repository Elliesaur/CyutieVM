using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>One field with the records of some sites. The sites also measure distances from it.</summary>
internal sealed class SliceTable
{
    private readonly TypeDefinition _layout;

    private SliceTable(TypeDefinition layout, FieldDefinition field)
    {
        _layout = layout;
        Field = field;
    }

    public FieldDefinition Field { get; }

    public int Records { get; private set; }

    public static SliceTable Declare(IlTarget target)
    {
        var owner = target.Holder;
        var module = owner.DeclaringModule
                     ?? throw new EmissionException("This engine's holder belongs to no module.");

        var layout = new TypeDefinition(
            null,
            target.NextName(),
            TypeAttributes.NestedPrivate | TypeAttributes.Sealed | TypeAttributes.ExplicitLayout,
            module.DefaultImporter.ImportType(typeof(ValueType)));
        owner.NestedTypes.Add(layout);

        var field = new FieldDefinition(
            target.NextName(), EngineAccess.Field, new FieldSignature(layout.ToTypeSignature()))
        {
            FieldRva = new DataSegment([]),
            HasFieldRva = true
        };
        owner.Fields.Add(field);

        return new SliceTable(layout, field);
    }

    public int Take()
    {
        return Records++ * SliceSite.RecordBytes;
    }

    /// <summary>Sizes the field to fit the records taken.</summary>
    public void Close()
    {
        var size = (uint)(Records * SliceSite.RecordBytes);
        _layout.ClassLayout = new ClassLayout(1, size);
        Field.FieldRva = new DataSegment(new byte[size]);
    }
}
