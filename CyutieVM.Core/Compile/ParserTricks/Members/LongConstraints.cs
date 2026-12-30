using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Adds a generic type whose parameters are each constrained to the next one.</summary>
internal sealed class LongConstraints : ImageTrick
{
    private const int Length = 10000;

    public override string Name => "long-constraints";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Apply(ImageEditor image)
    {
        var owner = image.Encode(CodedIndex.TypeOrMethodDef, TableIndex.TypeDef, image.AddType());
        var first = image.InsertGenericParameters(owner, Length);
        for (var at = 0; at < Length - 1; at++)
        {
            var next = image.Add(new TypeSpecificationRow(image.AddBlob([0x13, .. ImageEditor.Compress(at + 1)])));
            image.Insert(
                new GenericParameterConstraintRow(
                    first + (uint)at, image.Encode(CodedIndex.TypeDefOrRef, TableIndex.TypeSpec, next)),
                row => row.Owner);
        }
    }
}
